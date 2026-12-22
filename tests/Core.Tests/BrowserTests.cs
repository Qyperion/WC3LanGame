using System.Net;

using WC3LanGame.Core.Network;

namespace WC3LanGame.Core.Tests;

public class BrowserTests
{
    [Fact]
    public async Task Run_NetworkFailure_ContinuesAfterNetworkReturns()
    {
        using CancellationTokenSource cts = new();
        using FakeHost host = new();
        using FakePlayer player = new();
        // Windows refuses to send to this address, just as it does without a route to the host
        using Browser browser = new(IPAddress.Any, 5555, host.GetHostInfo(), player.EndPoint, cts.Token);
        List<string> events = [];
        browser.NetworkLost += (_, _) => events.Add("lost");
        browser.NetworkRestored += (_, _) => events.Add("restored");
        browser.GameFound += (_, _) => events.Add("found");

        browser.Run();
        await Wait.UntilAsync(() => !browser.IsNetworkAvailable);
        browser.HostAddress = host.Address;
        await Wait.UntilAsync(() => browser.CurrentGame != null);
        await cts.CancelAsync();

        Assert.True(browser.IsNetworkAvailable);
        Assert.Equal(["lost", "restored", "found"], events);
    }
}
