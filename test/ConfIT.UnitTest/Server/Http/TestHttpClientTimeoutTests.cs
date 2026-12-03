using System.Diagnostics;
using ConfIT.Model;
using ConfIT.Runner.Http;
using ConfIT.UnitTest.Pipeline;

namespace ConfIT.UnitTest.Server.Http;

public class TestHttpClientTimeoutTests
{
    private static TestApi Get() => new()
    {
        Request  = new HttpTestRequest { Method = "GET", Path = "/slow" },
        Response = new HttpTestResponse { StatusCode = 200 }
    };

    private static TestHttpClient ClientAnsweringAfter(TimeSpan delay, TimeSpan? clientTimeout = null)
    {
        var stub = new StubHandler(async _ =>
        {
            await Task.Delay(delay);
            return new StubResponse();
        });
        return new TestHttpClient(new System.Net.Http.HttpClient(stub)
        {
            BaseAddress = new Uri("http://timeout.test"),
            Timeout     = clientTimeout ?? TimeSpan.FromSeconds(100)
        });
    }

    private static HttpExchange NewExchange() => new(new HeaderRedactor(null, null));

    [Fact]
    public async Task Execute_ServiceSlowerThanTheTimeout_ThrowsATimeoutNamingTheLimitBeforeTheServiceAnswers()
    {
        // Given
        using var client = ClientAnsweringAfter(TimeSpan.FromSeconds(5));
        var clock        = Stopwatch.StartNew();

        // When
        var act = () => client.Execute(Get(), NewExchange(), TimeSpan.FromMilliseconds(300));

        // Then
        (await act.Should().ThrowAsync<TimeoutException>())
            .WithMessage("The request did not complete within 300 ms (api.request.timeoutMs)")
            .WithInnerException<OperationCanceledException>();
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Execute_ServiceFasterThanTheTimeout_ReturnsTheResponse()
    {
        // Given
        using var client = ClientAnsweringAfter(TimeSpan.FromMilliseconds(20));

        // When
        var response = await client.Execute(Get(), NewExchange(), TimeSpan.FromSeconds(5));

        // Then
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Execute_NoTimeoutGiven_TheClientsOwnTimeoutStillSurfacesAsItDidBefore()
    {
        // Given — the wrapped client gives up after 200 ms on its own
        using var client = ClientAnsweringAfter(TimeSpan.FromSeconds(5), clientTimeout: TimeSpan.FromMilliseconds(200));

        // When
        var act = () => client.Execute(Get(), NewExchange(), timeout: null);

        // Then
        await act.Should().ThrowAsync<TaskCanceledException>();
    }

    [Fact]
    public void Timeout_ClientTimeoutConfigured_ReportsTheWrappedClientsTimeout()
    {
        using var client = ClientAnsweringAfter(TimeSpan.Zero, clientTimeout: TimeSpan.FromSeconds(7));
        client.Timeout.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void Reset_AfterARequest_ForgetsEverythingItRecorded()
    {
        // Given
        var exchange = NewExchange();
        exchange.BeginRequest("GET", "http://x/y", "body");
        exchange.Complete(TimeSpan.FromSeconds(1));

        // When
        exchange.Reset();

        // Then
        exchange.RequestAttempted.Should().BeFalse();
        exchange.Url.Should().BeNull();
        exchange.Elapsed.Should().Be(TimeSpan.Zero);
        exchange.RequestHeaders.Should().BeEmpty();
    }
}
