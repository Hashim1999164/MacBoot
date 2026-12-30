using MacBoot.Installer;
using MacBoot.Storage;

namespace MacBoot.UI.Tests;

/// <summary>Takes the worker's place, so that a test decides what it says and when.</summary>
internal sealed class FakeWorker
{
    private TaskCompletionSource _end = new();
    private IProgress<BuildProgress>? _progress;

    /// <summary>How many times it was asked to create an installer.</summary>
    public int Jobs { get; private set; }

    public HeldDrive? Drive { get; private set; }

    public string? Installer { get; private set; }

    public bool WasToldToStop { get; private set; }

    /// <summary>The real one may take a moment. Then <see cref="Stop"/> ends it.</summary>
    public bool StopsAtOnce { get; set; } = true;

    public Task RunAsync(HeldDrive drive, string installer, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        (Jobs, Drive, Installer, WasToldToStop, _progress, _end) = (Jobs + 1, drive, installer, false, progress, new TaskCompletionSource());
        cancel.Register(() =>
        {
            WasToldToStop = true;
            if (StopsAtOnce)
            {
                Stop();
            }
        });
        return _end.Task;
    }

    public void Report(BuildStage stage, long done = 0, long total = 0) => _progress!.Report(new BuildProgress(stage, done, total));

    public void Finish() => _end.SetResult();

    public void Fail(Exception error) => _end.SetException(error);

    public void Stop() => _end.SetCanceled();
}
