using System.IO;
using System.Threading.Tasks;
using ConfIT.Model;
using ConfIT.Runner.Http;
using WireMock.Logging;
using WireMock.RequestBuilders;
using WireMock.ResponseProviders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Settings;

namespace ConfIT.Runner.Mock;

public class HttpMockServer : IDisposable
{
    private static readonly TimeSpan PortReleaseWait = TimeSpan.FromMilliseconds(500);

    private readonly WireMockServer _server;
    private readonly int? _port;
    private IReadOnlyList<MockStub> _stubs = new List<MockStub>();
    private bool _strict;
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
        _port = PortOf(url);
        if (_port is { } port && !LoopbackPortIsFree(port))
            throw PortInUse(url, null);

        try
        {
            _server = WireMockServer.Start(settings);
        }
        catch (Exception exception) when (IsAddressInUse(exception))
        {
            throw PortInUse(url, exception);
        }
    }

    private static InvalidOperationException PortInUse(string url, Exception? cause) => new(
        $"mock.url {url} is in use, most likely by a test of another class running in parallel. Put the test classes " +
        "that share a mock.url in one xUnit [Collection] with a collection fixture, and call base.Dispose() in any " +
        "Dispose override.", cause);

    // The port of http://host:port, including a wildcard host (http://*:8888) that Uri cannot parse.
    private static int? PortOf(string url) =>
        System.Text.RegularExpressions.Regex.Match(url, @"^[a-zA-Z]+://[^/]*:(\d+)") is { Success: true } match
            ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : null;

    private static bool LoopbackPortIsFree(int port)
    {
        // ReuseAddress: a port the previous test's server just closed (TIME_WAIT) is free; one with a listener is not.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        listener.Server.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, true);
        try
        {
            listener.Start();
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
        finally
        {
            listener.Stop();
        }
    }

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
        WaitForPortRelease();
    }

    // Stopping the server returns about a millisecond before the operating system closes its listening socket, so a
    // server built straight afterwards (the first test of a suite, right after the setup hook's server) found the
    // port taken. Waiting here makes "disposed" mean "the port is free", as AppLauncher.Dispose does for its port.
    // A port another server took over in that moment is not waited for beyond the limit.
    private void WaitForPortRelease()
    {
        if (_port is not { } port) return;

        var deadline = DateTime.UtcNow + PortReleaseWait;
        while (!LoopbackPortIsFree(port) && DateTime.UtcNow < deadline)
            System.Threading.Thread.Sleep(2);
    }

    /// <summary>
    ///     Resets the server, then registers the test's interactions: one mapping each, whose guid is how a call is
    ///     later attributed to its stub. A mistake in the definition is reported here, before the first request.
    /// </summary>
    /// <exception cref="InvalidDataException">an interaction's response or <c>verify</c> is inconsistent</exception>
    public void Initialize(TestMock mock)
    {
        _server.Reset();
        _stubs  = new List<MockStub>();
        _strict = mock?.Strict == true;                 // a strict mock with no stubs rejects every outbound call

        if (mock?.Interactions is not { Count: > 0 }) return;

        var stubs = new List<MockStub>();
        for (var index = 0; index < mock.Interactions.Count; index++)
        {
            var interaction = mock.Interactions[index];
            if (interaction?.Request is null) continue;
            if (string.IsNullOrWhiteSpace(interaction.Request.Method))
                throw new InvalidDataException($"mock.interactions[{index}]: request.method is missing; use GET, PUT, PATCH, POST or DELETE");
            if (string.IsNullOrWhiteSpace(interaction.Request.Path))
                throw new InvalidDataException($"mock.interactions[{index}]: request.path is missing; a stub matches a path");

            var label = $"mock.interactions[{index}] ({MockStub.Describe(interaction.Request)})";
            ValidateResponses(interaction, label);
            if (interaction.ResponseEntries.Count == 0) continue;     // skipped, as before MOCK-001 (a recorded decision)

            try
            {
                TestHttpClient.HttpMethodOf(interaction.Request.Method);     // the same methods as the test's own request
            }
            catch (NotSupportedException exception)
            {
                throw new NotSupportedException($"{label}: {exception.Message} Use GET, PUT, PATCH, POST or DELETE.", exception);
            }

            stubs.Add(SetUpMock(interaction, MockStub.PathAndParams(interaction.Request, label)));
        }

        _stubs = stubs;
    }

    private static void ValidateResponses(MockInteraction interaction, string label)
    {
        if (interaction.Response is not null && interaction.Responses is not null)
            throw new InvalidDataException($"{label}: has both 'response' and 'responses'; use one of them");
        if (interaction.Responses is { Count: 0 })
            throw new InvalidDataException($"{label}: 'responses' is empty; list at least one response");
        if (interaction.Responses?.Any(entry => entry is null) == true)
            throw new InvalidDataException($"{label}: an entry of 'responses' is empty");
        ValidateResponseFields(interaction, label);
        if (interaction.Verify is null) return;

        if (interaction.ResponseEntries.Count == 0)
            throw new InvalidDataException($"{label}: 'verify' needs a 'response' or 'responses' to count calls to");

        CallChecker.Validate(interaction.Verify, label);
    }

    private static void ValidateResponseFields(MockInteraction interaction, string label)
    {
        for (var index = 0; index < interaction.ResponseEntries.Count; index++)
            MockResponseRules.Validate(interaction.ResponseEntries[index],
                interaction.Responses is null ? label : $"{label} responses[{index}]");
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
    ///     against the stubs it declared. Run once, after the last attempt, so every attempt's calls are counted. A call
    ///     is logged by the server just after its response is written, so the log can be a moment behind the test's
    ///     response: a failure is re-read for a moment before it is believed, and a pass on a check a late call could
    ///     break (<c>count</c>, <c>max</c>, <c>mock.strict</c>) waits until the log has been quiet for a while. A test
    ///     whose checks only a missing call can fail pays no wait when they pass.
    /// </summary>
    /// <returns>The failures, in the order the stubs are declared, then the unmatched requests; empty when all is well.</returns>
    internal async Task<IReadOnlyList<string>> VerifyAsync(TimeSpan settle)
    {
        var deadline = DateTime.UtcNow + settle;
        var failures = Check();
        while (failures.Count > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(LogPollInterval);
            failures = Check();
        }

        if (failures.Count > 0 || !HasUpperBound()) return failures;

        await WaitForQuietLog(deadline);
        return Check();
    }

    private static readonly TimeSpan LogPollInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan LogQuietWindow  = TimeSpan.FromMilliseconds(100);

    // A check that more calls could still fail: an exact or maximum count, or a strict mock (any unmatched call).
    private bool HasUpperBound() =>
        _strict || _stubs.Any(stub => stub.Verify is { Count: not null } or { Max: not null });

    // Waits until no call has been logged for the quiet window, or the deadline passes.
    private async Task WaitForQuietLog(DateTime deadline)
    {
        var count      = _server.LogEntries.Count();
        var quietSince = DateTime.UtcNow;
        while (DateTime.UtcNow - quietSince < LogQuietWindow && DateTime.UtcNow < deadline)
        {
            await Task.Delay(LogPollInterval);
            var now = _server.LogEntries.Count();
            if (now == count) continue;

            count      = now;
            quietSince = DateTime.UtcNow;
        }
    }

    private IReadOnlyList<string> Check()
    {
        var entries  = _server.LogEntries;
        var failures = new List<string>();

        foreach (var stub in _stubs.Where(stub => stub.Verify is not null))
        {
            var actual  = entries.Count(entry => entry.MappingGuid == stub.Id && CallChecker.IsCounted(stub.Verify!, entry));
            var failure = CallChecker.CountFailure(stub, actual);
            if (failure is not null) failures.Add(failure);
        }

        if (_strict)
            failures.AddRange(CallChecker.UnmatchedFailures(entries.Where(entry => entry.MappingGuid is null), _stubs));

        return failures;
    }

    #endregion
}
