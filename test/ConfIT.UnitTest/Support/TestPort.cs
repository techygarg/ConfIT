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
    //
    // Test hosts run side by side (the net9.0 and net10.0 hosts of one `make unit`, a gate beside a local run, two
    // checkouts), so each host owns a block of ports for its life: it claims one by keeping a listener open on the
    // block's first port, which no other host can then claim, and hands out only the ports after it. Two hosts can
    // never draw the same port, whatever framework or checkout they come from. A whole run asks for 134 ports (both
    // frameworks), so a block of 200 serves a run with one claim; a host that uses a block up claims another.
    private const int FirstPort = 20000;
    private const int LastPort  = 30000;
    private const int BlockSize = 200;

    private static readonly object          Gate   = new();
    private static readonly List<TcpListener> Claims = new();   // never stopped: closing one would give the block back
    private static int _next;                                    // the next port of the current block
    private static int _blockEnd;                                // one past its last port

    /// <summary>
    ///     A port nothing listens on now, in a block only this test host draws from, and not handed out before, so two
    ///     parallel tests never get the same one.
    /// </summary>
    internal static int GetFree()
    {
        lock (Gate)
        {
            while (true)
            {
                while (_next < _blockEnd)
                {
                    var port = _next++;
                    if (CanBind(port)) return port;
                }

                ClaimBlock();
            }
        }
    }

    // Starts at a random block, so hosts that start together do not all try the same one, and takes the first whose
    // first port can be listened on. That listener is the claim.
    private static void ClaimBlock()
    {
        const int blocks = (LastPort - FirstPort) / BlockSize;
        var start = Random.Shared.Next(blocks);

        for (var offset = 0; offset < blocks; offset++)
        {
            var first    = FirstPort + (start + offset) % blocks * BlockSize;
            var listener = new TcpListener(IPAddress.Loopback, first);
            try
            {
                listener.Start();
            }
            catch (SocketException)
            {
                continue;
            }

            Claims.Add(listener);
            _next     = first + 1;
            _blockEnd = first + BlockSize;
            return;
        }

        throw new InvalidOperationException($"No free block of {BlockSize} ports in {FirstPort}-{LastPort}");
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
