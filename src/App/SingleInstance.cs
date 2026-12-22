using System.Runtime.InteropServices;

namespace WC3LanGame.App;

/// <summary>
/// Lets only one copy of the app run: two of them would announce every game twice.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\WC3LanGame.Instance";
    private const string ActivationEventName = @"Local\WC3LanGame.Activation";
    private const int AnyProcess = -1;

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activationEvent;
    private readonly RegisteredWaitHandle _activationWait;

    /// <summary>Raised on a background thread when the user starts the app again.</summary>
    public event EventHandler ActivationRequested;

    private SingleInstance(Mutex mutex)
    {
        _mutex = mutex;
        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        _activationWait = ThreadPool.RegisterWaitForSingleObject(_activationEvent,
            (_, _) => ActivationRequested?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <returns>null if the app is already running. In this case the running copy is asked to show its window</returns>
    public static SingleInstance TryCreate()
    {
        try
        {
            var mutex = new Mutex(false, MutexName, out var isCreated);
            if (isCreated)
                return new SingleInstance(mutex);

            mutex.Dispose();

            // Only the process that the user has just started may let another one come to the foreground
            AllowSetForegroundWindow(AnyProcess);
            using EventWaitHandle activationEvent = new(false, EventResetMode.AutoReset, ActivationEventName);
            activationEvent.Set();
        }
        catch (UnauthorizedAccessException)
        {
            // The running copy was started as administrator, so it cannot be asked to show its window
            MessageBox.Show("WC3 Lan Game is already running as administrator.", "WC3 Lan Game",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        return null;
    }

    public void Dispose()
    {
        _activationWait.Unregister(null);
        _activationEvent.Dispose();
        _mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
