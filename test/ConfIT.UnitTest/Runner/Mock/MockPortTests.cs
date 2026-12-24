using System.Net;
using System.Net.Sockets;
using ConfIT.Runner.Mock;

namespace ConfIT.UnitTest.Runner.Mock;

public class MockPortTests
{
    [Theory]
    [InlineData("http://localhost:8888", 8888)]
    [InlineData("http://*:8888", 8888)]
    [InlineData("http://+:81/x", 81)]
    [InlineData("https://127.0.0.1:5001/", 5001)]
    [InlineData("http://localhost:9999/a:12", 9999)]
    [InlineData("http://[::1]:7000", 7000)]
    [InlineData("http://[::1]/", null)]
    [InlineData("http://localhost/", null)]
    [InlineData("localhost:80", null)]
    public void Of_Url_ReadsThePortAfterTheHost(string url, int? expected) =>
        MockPort.Of(url).Should().Be(expected);

    [Fact]
    public void IsFree_PortWithAListener_IsFalseUntilTheListenerStops()
    {
        // Given
        var port     = TestPort.GetFree();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();

        // When
        var whileListening = MockPort.IsFree(port);
        listener.Stop();
        MockPort.WaitUntilFree(port);   // the operating system can keep the socket a moment after Stop

        // Then
        whileListening.Should().BeFalse();
        MockPort.IsFree(port).Should().BeTrue();
    }
}
