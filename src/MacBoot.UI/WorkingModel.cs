using MacBoot.Core;
using MacBoot.Installer;

namespace MacBoot.UI;

/// <summary>One line in the list of steps. It's waiting when it's neither running nor done.</summary>
internal sealed record Step(string Text, bool IsRunning, bool IsDone)
{
    public bool IsWaiting => !IsRunning && !IsDone;
}

/// <summary>The page for the time in which the worker creates the installer. Every number on it comes from the worker.</summary>
internal sealed class WorkingModel(TimeProvider? clock = null) : Observable, IProgress<BuildProgress>, ITimed, IDisposable
{
    private static readonly (BuildStage Stage, string Running, string Done)[] Stages =
    [
        (BuildStage.CheckingInstaller, "Checking the installer", "Installer checked"),
        (BuildStage.PreparingDrive, "Preparing the USB drive", "USB drive prepared"),
        (BuildStage.WritingFiles, "Writing installer files", "Installer files written"),
        (BuildStage.VerifyingDrive, "Checking the USB drive", "USB drive checked"),
    ];

    private readonly SynchronizationContext? _window = SynchronizationContext.Current;
    private readonly CancellationTokenSource _cancel = new();
    private readonly Times _times = new(clock ?? TimeProvider.System);
    private volatile bool _hasBegunErasing;
    private BuildStage? _stage;

    public IReadOnlyList<Step> Steps { get; private set => Set(ref field, value); } = StepsAt(null);

    /// <summary>How much of the current step is done, for example "64%". Empty when nobody knows.</summary>
    public string Percent { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>The same from 0 to 1.</summary>
    public double Fraction { get; private set => Set(ref field, value); }

    /// <summary>True while there's no number to show.</summary>
    public bool IsIndeterminate { get; private set => Set(ref field, value); } = true;

    /// <summary>What's happening right now.</summary>
    public string Detail { get; private set => Set(ref field, value); } = "Waiting for permission. When Windows asks, choose Yes.";

    /// <summary>For example "8.4 GB of 13.1 GB". Empty when nobody knows.</summary>
    public string Amount { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>For example "4:12 elapsed · about 3 minutes left in this step". Empty while Windows asks for permission.</summary>
    public string Time { get; private set => Set(ref field, value); } = string.Empty;

    public bool IsCancelling { get; private set => Set(ref field, value); }

    /// <summary>From here on, stopping leaves a drive that's of no use.</summary>
    public bool HasBegunErasing => _hasBegunErasing;

    public CancellationToken Cancelled => _cancel.Token;

    /// <summary>Called from the background, about ten times a second.</summary>
    public void Report(BuildProgress value)
    {
        // Not left to the window, so that it's true before anybody can hear that the job has failed.
        _hasBegunErasing |= value.Stage != BuildStage.CheckingInstaller;
        if (_window is null)
        {
            Show(value);
        }
        else
        {
            _window.Post(_ => Show(value), null);
        }
    }

    public void Tick() => Time = _times.Describe(IsCancelling ? string.Empty : " in this step");

    public async Task CancelAsync()
    {
        (IsCancelling, IsIndeterminate, Percent, Amount, Detail) = (true, true, string.Empty, string.Empty, "Cancelling");
        _times.Restart();
        Tick();
        await _cancel.CancelAsync();
    }

    public void Dispose() => _cancel.Dispose();

    private void Show(BuildProgress value)
    {
        if (IsCancelling)
        {
            return;
        }

        if (_stage != value.Stage)
        {
            Log.Write($"Step: {value.Stage}");
            _stage = value.Stage;
            Steps = StepsAt(value.Stage);
            _times.Start();
            Tick();
        }

        Detail = Stages.Single(step => step.Stage == value.Stage).Running;
        _times.Add(value.Done, value.Total);
        IsIndeterminate = value.Total <= 0;
        Fraction = IsIndeterminate ? 0 : (double)value.Done / value.Total;

        // Rounded down, so that it never says 100% before it's true.
        Percent = IsIndeterminate ? string.Empty : $"{100 * value.Done / value.Total}%";
        Amount = IsIndeterminate ? string.Empty : $"{ByteSize.Format(value.Done)} of {ByteSize.Format(value.Total)}";
    }

    private static Step[] StepsAt(BuildStage? current) =>
        [.. Stages.Select(step => step.Stage < current ? new Step(step.Done, false, true) : new Step(step.Running, step.Stage == current, false))];
}
