using System.Net;
using System.Net.Sockets;
using LaunchDeck.Core.Network;

namespace LaunchDeck.Tests;

public sealed class NetworkTests
{
    [Theory]
    [InlineData(0x5000u, 80)]
    [InlineData(0xB80Bu, 3000)]
    [InlineData(0x3714u, 5175)]
    [InlineData(0x901Fu, 8080)]
    [InlineData(0xFFFFu, 65535)]
    public void ConvertNetworkPort_ConvertsBigEndianCorrectly(uint rawPort, ushort expected)
    {
        Assert.Equal(expected, PortScanner.ConvertNetworkPort(rawPort));
    }

    [Fact]
    public void PortScanner_DiscoversEphemeralLoopbackListener_WithoutSubprocesses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var scanner = new PortScanner();
        var ports = scanner.ScanListeningPorts(new Dictionary<int, string> { [port] = "Test Ephemeral" });

        var match = Assert.Single(ports, p => p.Port == port && p.Pid == Environment.ProcessId);
        Assert.Equal("Test Ephemeral", match.MatchedWorkLabel);
        Assert.True(match.IsProtected); // Self PID must be marked protected
    }

    [Fact]
    public void PortKiller_EvaluateSafety_BlocksSystemSelfAndNeverSeedGui()
    {
        Assert.False(PortKiller.EvaluateSafety(0, "Idle").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4, "System").Allowed);
        Assert.False(PortKiller.EvaluateSafety(Environment.ProcessId, "dotnet").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4242, "svchost").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4243, "lsass").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4244, "brave").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4245, "chrome.exe").Allowed);
        Assert.False(PortKiller.EvaluateSafety(4246, "explorer").Allowed);

        var allowed = PortKiller.EvaluateSafety(999999, "node", new HashSet<int> { Environment.ProcessId });
        Assert.True(allowed.Allowed);
    }
}
