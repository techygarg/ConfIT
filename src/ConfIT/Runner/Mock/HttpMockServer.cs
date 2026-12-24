using System.IO;
using System.Threading.Tasks;
using ConfIT.Model;
using WireMock.Logging;
using WireMock.RequestBuilders;
using WireMock.ResponseProviders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Settings;

namespace ConfIT.Runner.Mock;

public class HttpMockServer : IDisposable
{
    private readonly WireMockServer _server;
    private readonly int? _port;
    private MockCallVerifier _verifier;
    private bool _disposed;

    /// <exception cref="InvalidOperationException">
    ///     the URL is in use: xUnit builds a test class instance, and with it a mock server, for every test, and runs test
    ///     classes in parallel, so two classes on one mock.url collide unless they share a collection
    /// </exception>
    public HttpMockServer(string url, bool enableLogs)
    {
        var settings = new WireMockServerSettings { Urls = [url] };
        if (enableLogs)
            settings.Logger = new WireMockConsoleLogger();

        // WireMock reports a port in use only after its 10 s start timeout; a quick check on the loopback port says so at once.
        _port = MockPort.Of(url);
        if (_port is { } port && !MockPort.IsFree(port))
            throw PortInUse(url, null);

        try
        {
            _server = WireMockServer.Start(settings);
        }
        catch (Exception exception) when (IsAddressInUse(exception))
        {
            throw PortInUse(url, exception);
        }

        _verifier = CallVerifier([], strict: false);
    }

    private static InvalidOperationException PortInUse(string url, Exception? cause) => new(
        $"mock.url {url} is in use, most likely by a test of another class running in parallel. Put the test classes " +
        "that share a mock.url in one xUnit [Collection] with a collection fixture, and call base.Dispose() in any " +
        "Dispose override.", cause);

    // Kestrel's AddressInUseException derives from IOException and wraps a SocketException; WireMock wraps both.
    private static bool IsAddressInUse(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressAlreadyInUse }
                || current.GetType().Name == "AddressInUseException")
                return true;
            if (current is AggregateException aggregate && aggregate.InnerExceptions.Any(IsAddressInUse))
                return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _server.Dispose();
        if (_port is { } port) MockPort.WaitUntilFree(port);
    }

    /// <summary>
    ///     Resets the server, then registers the test's interactions: one mapping each, whose guid is how a call is
    ///     later attributed to its stub. A mistake in the definition is reported here, before the first request.
    /// </summary>
    /// <exception cref="InvalidDataException">an interaction's response or <c>verify</c> is inconsistent</exception>
    /// <exception cref="NotSupportedException">a stub that answers names an HTTP method the mock does not support</exception>
    public void Initialize(TestMock mock)
    {
        _server.Reset();
        var strict = mock?.Strict == true;
        _verifier  = CallVerifier([], strict);                  // a strict mock with no stubs rejects every outbound call

        if (mock?.Interactions is not { Count: > 0 }) return;

        var stubs = new List<MockStub>();
        for (var index = 0; index < mock.Interactions.Count; index++)
        {
            var interaction = mock.Interactions[index];
            if (interaction?.Request is null) continue;     // nothing to match: left out
            MockInteractionRules.Validate(index, interaction);
            if (!MockInteractionRules.HasAnswer(interaction)) continue;   // nothing to answer with: left out

            var label = MockInteractionRules.Label(index, interaction);
            stubs.Add(SetUpMock(interaction, MockStub.PathAndParams(interaction.Request, label)));
        }

        _verifier = CallVerifier(stubs, strict);
    }

    private MockStub SetUpMock(MockInteraction interaction, (string Path, Dictionary<string, string> Params) target)
    {
        var id       = Guid.NewGuid();
        var provider = interaction.Responses is null
            ? BuildResponse(interaction.Response)
            : new SequencedResponseProvider(interaction.Responses.Select(BuildResponse).ToList());

        var (path, queryParams) = target;
        _server
            .Given(
                Request.Create()
                    .UsingMethod(interaction.Request.Method)
                    .WithPath(path)
                    .WithQueryParams(queryParams)
                    .WithHeaders(interaction.Request.Headers)
                    .WithBodyIfProvided(interaction.Request.Body)
            )
            .WithGuid(id)
            .RespondWith(provider);

        return new MockStub(id, MockStub.Describe(interaction.Request), interaction.Verify);
    }

    // A fault drops the connection; anything else is a WireMock reply. Either may wait first (`delayMs`). The
    // Content-Type is the stub's `contentType`, else its own Content-Type header, else JSON, so a text or XML stub
    // is never sent as JSON and an existing JSON stub is unchanged.
    private static IResponseProvider BuildResponse(HttpTestResponse response)
    {
        var delay = TimeSpan.FromMilliseconds(response.DelayMs ?? 0);
        if (response.Fault is { } fault)
            return new FaultResponseProvider(MockFault.Parse(fault, "fault"), delay);

        var reply = Response.Create()
            .WithStatusCode(response.StatusCode)
            .WithHeadersIfProvided(response.Headers)
            .WithHeader("Content-Type", response.ContentType?.Trim() ?? MockResponseRules.ContentTypeHeader(response) ?? "application/json");

        if (delay > TimeSpan.Zero)
            reply.WithDelay(delay);

        return (IResponseProvider)(response.BodyText is not null
            ? reply.WithBody(response.BodyText)
            : reply.WithBodyIfProvided(response.Body));
    }

    #region Verification

    /// <summary>
    ///     Judges the calls the service made during the test against its <c>verify</c> blocks and, for a strict mock,
    ///     against the stubs it declared (see <see cref="MockCallVerifier" />). Run once, after the last attempt.
    /// </summary>
    /// <returns>The failures, in the order the stubs are declared, then the unmatched requests; empty when all is well.</returns>
    internal Task<IReadOnlyList<string>> VerifyAsync(TimeSpan settle) => _verifier.VerifyAsync(settle);

    private MockCallVerifier CallVerifier(IReadOnlyList<MockStub> stubs, bool strict) =>
        new(() => _server.LogEntries, stubs, strict);

    #endregion
}
