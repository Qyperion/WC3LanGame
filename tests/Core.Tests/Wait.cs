namespace WC3LanGame.Core.Tests;

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, int timeoutMs = 10_000)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(timeoutMs);

        while (!condition())
        {
            Assert.False(timeout.IsCancellationRequested, $"The condition was not met in {timeoutMs} ms");
            await Task.Delay(10, CancellationToken.None);
        }
    }
}
