using System.Runtime.Versioning;
using MacBoot.Core;
using Windows.Win32;
using Windows.Win32.System.Power;

namespace MacBoot.Storage;

/// <summary>Keeps the PC awake while a drive is written, because going to sleep would disconnect it, and during a download.</summary>
public static class SleepGuard
{
    /// <summary>
    /// Lasts until the calling thread ends. The screen may still turn off. Source:
    /// https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate
    /// It doesn't always help on battery. PCs with Modern Standby end requests like this five minutes after the time at which
    /// they would have gone to sleep: https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-powersetrequest
    /// Nobody can keep the user from closing the lid either. The writing then goes on after waking up, or stops with a
    /// message if the drive was reset meanwhile.
    /// </summary>
    [SupportedOSPlatform("windows10.0")]
    public static void StayAwake()
    {
        if (PInvoke.SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS | EXECUTION_STATE.ES_SYSTEM_REQUIRED) == 0)
        {
            Log.Write("Windows didn't agree to stay awake.");
        }
    }

    /// <summary>The same until the result is disposed, for work that isn't done by a single thread.</summary>
    [SupportedOSPlatform("windows10.0")]
    public static IDisposable Begin()
    {
        var end = new End();
        new Thread(() =>
        {
            StayAwake();
            end.Wait();
        })
        { IsBackground = true, Name = "Stay awake" }.Start();
        return end;
    }

    private sealed class End : IDisposable
    {
        private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Wait() => _over.Task.Wait();

        public void Dispose() => _over.TrySetResult();
    }
}
