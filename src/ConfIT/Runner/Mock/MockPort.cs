using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;

namespace ConfIT.Runner.Mock;

/// <summary>
///     The loopback port a mock server listens on: which one a <c>mock.url</c> names, whether it is free, and waiting
///     until it is again once the server has stopped.
/// </summary>
internal static class MockPort
{
    private static readonly TimeSpan ReleaseWait = TimeSpan.FromMilliseconds(500);

    // The port of http://host:port, including a wildcard host (http://*:8888) that Uri cannot parse. The colons of an
    // IPv6 host in brackets (http://[::1]:7000) belong to the host, so a URL with no port after it has none.
    internal static int? Of(string url) =>
        Regex.Match(url, @"^[a-zA-Z]+://(?:\[[^\]/]*\]|[^/\[\]]*):(\d+)") is { Success: true } match
            ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : null;

    internal static bool IsFree(int port)
    {
        // ReuseAddress: a port the previous test's server just closed (TIME_WAIT) is free; one with a listener is not.
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try
        {
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            listener.Stop();
        }
    }

    // Stopping the server returns about a millisecond before the operating system closes its listening socket, so a
    // server built straight afterwards (the first test of a suite, right after the setup hook's server) found the
    // port taken. Waiting here makes "disposed" mean "the port is free", as AppLauncher.Dispose does for its port.
    // A port another server took over in that moment is not waited for beyond the limit.
    internal static void WaitUntilFree(int port)
    {
        var deadline = DateTime.UtcNow + ReleaseWait;
        while (!IsFree(port) && DateTime.UtcNow < deadline)
            Thread.Sleep(2);
    }
}
