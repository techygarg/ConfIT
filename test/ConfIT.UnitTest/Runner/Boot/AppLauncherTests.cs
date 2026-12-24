using System.Net.Sockets;
using ConfIT.Runner.Boot;

namespace ConfIT.UnitTest.Runner.Boot;

public class AppLauncherTests
{
    #region Validation

    [Fact]
    public void Start_EmptyCommand_ThrowsArgumentException()
    {
        var config = new AppLauncherConfig
        {
            Command   = "",
            Readiness = new ReadinessConfig { Port = TestPort.GetFree() }
        };
        Assert.Throws<ArgumentException>(() => AppLauncher.Start(config));
    }

    [Fact]
    public void Start_NeitherUrlNorPort_ThrowsArgumentException()
    {
        var config = new AppLauncherConfig { Command = "echo hello" };
        Assert.Throws<ArgumentException>(() => AppLauncher.Start(config));
    }

    [Fact]
    public void Start_BothUrlAndPort_ThrowsArgumentException()
    {
        var config = new AppLauncherConfig
        {
            Command   = "echo hello",
            Readiness = new ReadinessConfig { Url = "http://localhost:5000/", Port = 5000 }
        };
        Assert.Throws<ArgumentException>(() => AppLauncher.Start(config));
    }

    #endregion

    #region Port-in-use

    [Fact]
    public void Start_PortAlreadyInUse_ThrowsBeforeProcessStarts()
    {
        var port = TestPort.GetFree();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        try
        {
            var config = new AppLauncherConfig
            {
                Command   = "echo hello",
                Readiness = new ReadinessConfig { Port = port }
            };
            var ex = Assert.Throws<AppLauncherException>(() => AppLauncher.Start(config));
            Assert.Contains(port.ToString(), ex.Message);
            Assert.Contains("already in use", ex.Message);
        }
        finally
        {
            listener.Stop();
        }
    }

    #endregion

    #region Crash detection

    [Fact]
    public void Start_ProcessExitsWithErrorBeforeReady_ThrowsWithExitCode()
    {
        var config = new AppLauncherConfig
        {
            Command   = "exit 1",
            Readiness = new ReadinessConfig { Port = TestPort.GetFree(), TimeoutSeconds = 10, IntervalMs = 50 }
        };
        var ex = Assert.Throws<AppLauncherException>(() => AppLauncher.Start(config));
        Assert.Contains("exited with code", ex.Message);
        Assert.Contains("1", ex.Message);
    }

    [Fact]
    public void Start_ProcessExitsBeforeReady_ThrowsWithExitedMessage()
    {
        var config = new AppLauncherConfig
        {
            Command   = "exit 0",
            Readiness = new ReadinessConfig { Port = TestPort.GetFree(), TimeoutSeconds = 5, IntervalMs = 50 }
        };
        var ex = Assert.Throws<AppLauncherException>(() => AppLauncher.Start(config));
        Assert.Contains("before becoming ready", ex.Message);
    }

    [Fact]
    public void Start_NeverReady_RunsTheStopCommandAndShowsTheAppsOutput()
    {
        // Given — an app that prints a line and never listens; its stop command leaves a marker
        var marker = Path.Combine(Path.GetTempPath(), $"confit-stop-{Guid.NewGuid():N}");
        var config = new AppLauncherConfig
        {
            Command     = "echo starting-the-app; sleep 30",
            StopCommand = $"touch '{marker}'",
            GracePeriodSeconds = 0,
            Readiness   = new ReadinessConfig { Port = TestPort.GetFree(), TimeoutSeconds = 1, IntervalMs = 50 }
        };
        try
        {
            // When
            var ex = Assert.Throws<AppLauncherException>(() => AppLauncher.Start(config));

            // Then — stopped the way Dispose stops it, and the message says what the app printed
            Assert.True(File.Exists(marker), "the stop command did not run");
            Assert.Contains("starting-the-app", ex.Message);
        }
        finally
        {
            File.Delete(marker);
        }
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(5, -1)]
    public void Start_ReadinessTimingOutOfRange_ThrowsNamingIt(int timeoutSeconds, int intervalMs)
    {
        var config = new AppLauncherConfig
        {
            Command   = "echo hello",
            Readiness = new ReadinessConfig { Port = TestPort.GetFree(), TimeoutSeconds = timeoutSeconds, IntervalMs = intervalMs }
        };
        var ex = Assert.Throws<ArgumentException>(() => AppLauncher.Start(config));
        Assert.Contains("readiness", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Convenience overload

    [Fact]
    public void Start_StringOverloadWithEmptyCommand_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => AppLauncher.Start("", "http://localhost:5000/health"));
    }

    #endregion
}

public class TcpReadinessProbeTests
{
    [Fact]
    public void TryProbe_PortListening_ReturnsTrue()
    {
        var port = TestPort.GetFree();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        try
        {
            using var probe = new TcpReadinessProbe("localhost", port);
            Assert.True(probe.TryProbe());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void TryProbe_NothingListening_ReturnsFalse()
    {
        var port = TestPort.GetFree();
        using var probe = new TcpReadinessProbe("localhost", port, 300);
        Assert.False(probe.TryProbe());
    }
}

public class HttpReadinessProbeTests
{
    [Fact]
    public void TryProbe_ServerReturns200_ReturnsTrue()
    {
        var (listener, url) = TestPort.StartHttpListener();
        using var _ = TestPort.CloseQuietly(listener);

        Task.Run(() =>
        {
            var ctx = listener.GetContext();
            ctx.Response.StatusCode = 200;
            ctx.Response.Close();
        });

        using var probe = new HttpReadinessProbe(url);
        Assert.True(probe.TryProbe());

        listener.Stop();
    }

    [Fact]
    public void TryProbe_ServerReturns500_ReturnsFalse()
    {
        var (listener, url) = TestPort.StartHttpListener();
        using var _ = TestPort.CloseQuietly(listener);

        Task.Run(() =>
        {
            var ctx = listener.GetContext();
            ctx.Response.StatusCode = 500;
            ctx.Response.Close();
        });

        using var probe = new HttpReadinessProbe(url);
        Assert.False(probe.TryProbe());

        listener.Stop();
    }

    [Fact]
    public void TryProbe_NoServer_ReturnsFalse()
    {
        var port = TestPort.GetFree();
        using var probe = new HttpReadinessProbe($"http://localhost:{port}/health", 300);
        Assert.False(probe.TryProbe());
    }
}

internal static class TestPort
{
    /// <summary>
    ///     Starts an <see cref="HttpListener" /> on a free port. Between <see cref="GetFree" /> and the bind another
    ///     process can be handed the same port — the net9.0 and net10.0 test hosts run in parallel — so a bind that
    ///     loses that race tries another port instead of failing the test.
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
    private const int FirstPort = 20000;
    private const int LastPort  = 30000;

    private static readonly object        Gate       = new();
    private static readonly HashSet<int>  HandedOut  = new();

    /// <summary>
    ///     A port nothing listens on now and that this process has not handed out before, so two parallel tests never
    ///     get the same one. Another process (the other target framework's test host) draws from the same range at
    ///     random; a collision there is a one in ten thousand chance, and a bind that loses it can ask again.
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
