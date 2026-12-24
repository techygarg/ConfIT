using System.Net;
using System.Net.Sockets;

namespace ConfIT.UnitTest.Support;

/// <summary>Free loopback ports for the tests that start a real server.</summary>
internal static class TestPort
{
    /// <summary>
    ///     Starts an <see cref="HttpListener" /> on a free port. Between <see cref="GetFree" /> and the bind a process
    ///     that is not a test host can still take the port, so a bind that loses that race tries another port instead
    ///     of failing the test.
    /// </summary>
    internal static (HttpListener Listener, string Url) StartHttpListener()
    {
        for (var attempt = 1; ; attempt++)
        {
            var url      = $"http://localhost:{GetFree()}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(url);

            try
            {
                listener.Start();
                return (listener, url);
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                CloseQuietly(listener).Dispose();
            }
        }
    }

    /// <summary>
    ///     Closes a listener when disposed, and never throws. Closing an <see cref="HttpListener" /> re-opens its endpoint
    ///     to remove the prefix, which fails with "Address already in use" when the other target framework's test host
    ///     has taken the port in the meantime; a failed cleanup is not a failed test.
    /// </summary>
    internal static IDisposable CloseQuietly(HttpListener listener) => new QuietClose(listener);

    private sealed class QuietClose(HttpListener listener) : IDisposable
    {
        public void Dispose()
        {
            try { listener.Close(); }
            catch (HttpListenerException) { /* the port was taken by another test host */ }
        }
    }

    // Ports are drawn below every operating system's ephemeral range (Linux 32768 and up, macOS and Windows 49152
    // and up). A port asked of the OS (bind to 0) comes from that range, which is also where the outgoing connections
    // of every test and every other process on the machine get their source ports, and it is handed out again as soon
    // as it is released: a test that reserved it, then bound a server to it a moment later, could find it taken.
    // The net9.0 and net10.0 test hosts run in parallel, so each draws from a range of its own and they cannot meet.
#if NET10_0_OR_GREATER
    private const int FirstPort = 25000;
    private const int LastPort  = 30000;
#else
    private const int FirstPort = 20000;
    private const int LastPort  = 25000;
#endif

    private static readonly object        Gate       = new();
    private static readonly HashSet<int>  HandedOut  = new();

    /// <summary>
    ///     A port nothing listens on now and that this process has not handed out before, so two parallel tests never
    ///     get the same one.
    /// </summary>
    internal static int GetFree()
    {
        lock (Gate)
        {
            for (var attempt = 0; attempt < 500; attempt++)
            {
                var port = Random.Shared.Next(FirstPort, LastPort);
                if (HandedOut.Contains(port) || !CanBind(port)) continue;

                HandedOut.Add(port);
                return port;
            }
        }

        throw new InvalidOperationException($"No free port found in {FirstPort}-{LastPort}");
    }

    private static bool CanBind(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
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
}
