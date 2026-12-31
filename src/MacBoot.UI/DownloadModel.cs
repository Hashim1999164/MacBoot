using MacBoot.Core;
using MacBoot.Downloader;

namespace MacBoot.UI;

/// <summary>The page for the time in which an installer is downloaded. It can be paused, and every number on it is real.</summary>
internal sealed class DownloadModel : Observable, IProgress<DownloadProgress>, ITimed
{
    private readonly SynchronizationContext? _window = SynchronizationContext.Current;
    private readonly Downloads _downloads;
    private readonly MacInstaller _installer;
    private readonly string _folder;
    private readonly Times _times;
    private CancellationTokenSource? _stop;
    private Task<string?> _running = Task.FromResult<string?>(null);
    private DownloadProgress _latest;
    private DownloadStage? _stage;

    public DownloadModel(Downloads downloads, MacInstaller installer, string folder, TimeProvider? clock = null)
    {
        (_downloads, _installer, _folder, _times) = (downloads, installer, folder, new Times(clock ?? TimeProvider.System));
        Title = $"Downloading {installer.Name}";
    }

    public string Title { get; }

    public string FolderNote => $"It's saved in {_folder}. If you stop, MacBoot keeps what it has and goes on from there next time. Unfinished files end in .part.";

    public string Percent { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>From 0 to 1.</summary>
    public double Fraction { get; private set => Set(ref field, value); }

    public bool IsIndeterminate { get; private set => Set(ref field, value); } = true;

    /// <summary>What's happening right now.</summary>
    public string Detail { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>For example "8.4 GB of 18.0 GB · 9.8 MB per second". Empty when nobody knows.</summary>
    public string Amount { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>For example "4:12 elapsed · about 16 minutes left".</summary>
    public string Time { get; private set => Set(ref field, value); } = string.Empty;

    public bool IsRunning { get; private set => Set(ref field, value); }

    /// <summary>True from the click on "Pause" until everything has stopped.</summary>
    public bool IsStopping { get; private set => Set(ref field, value); }

    /// <summary>The words on the button that pauses and goes on.</summary>
    public string Switch { get; private set => Set(ref field, value); } = "Pause";

    public Problem? Problem { get; private set => Set(ref field, value); }

    /// <summary>Downloads, or goes on where it stopped. Returns the path when the file is complete, and null when it has stopped before.</summary>
    public Task<string?> RunAsync() => IsRunning ? _running : _running = DownloadAsync();

    /// <summary>Returns once nothing is written any more.</summary>
    public async Task PauseAsync()
    {
        if (IsRunning && !IsStopping)
        {
            (IsStopping, Detail) = (true, "Stopping");
            await _stop!.CancelAsync();
        }

        await _running;
    }

    /// <summary>Called from the background, about ten times a second.</summary>
    public void Report(DownloadProgress value)
    {
        if (_window is null)
        {
            Show(value);
        }
        else
        {
            _window.Post(_ => Show(value), null);
        }
    }

    public void Tick() => Time = _times.Describe();

    private async Task<string?> DownloadAsync()
    {
        (IsRunning, IsStopping, IsIndeterminate, Problem, Switch, _stage) = (true, false, true, null, "Pause", null);
        (Detail, Amount, Percent) = ("Asking Apple for the checksums", string.Empty, string.Empty);
        _times.Start();
        Tick();
        using var stop = _stop = new CancellationTokenSource();
        try
        {
            return await _downloads.Get(_installer, _folder, this, stop.Token);
        }
        catch (OperationCanceledException)
        {
            Log.Write("The download was stopped by the user.");
            Detail = "Paused";
        }
        catch (MacBootException error)
        {
            ErrorNotes.Log(error);
            (Problem, Detail) = (error.Problem, "Stopped");
        }
        finally
        {
            _times.Pause();
            (IsRunning, IsStopping, Switch) = (false, false, "Continue");
            Tick();
            ShowAmount();
        }

        return null;
    }

    private void Show(DownloadProgress value)
    {
        // A last report may come after the end. While it's stopping, the numbers still count: pieces that weren't complete are
        // taken off again.
        if (!IsRunning)
        {
            return;
        }

        if (_stage != value.Stage)
        {
            _stage = value.Stage;
            _times.Restart();
            Detail = IsStopping ? Detail : value.Stage == DownloadStage.CheckingFile ? "Checking what's in the folder already" : "Downloading from Apple";
            Tick();
        }

        _latest = value;
        _times.Add(value.Done, value.Total);
        ShowAmount();
    }

    private void ShowAmount()
    {
        if (_stage is null || _latest.Total <= 0)
        {
            IsIndeterminate = IsRunning;
            return;
        }

        IsIndeterminate = false;
        Fraction = (double)_latest.Done / _latest.Total;
        Percent = $"{100 * _latest.Done / _latest.Total}%";
        var speed = IsRunning && _stage == DownloadStage.Downloading && _times.BytesPerSecond is { } bytes ? $" · {ByteSize.Format((long)bytes)} per second" : string.Empty;
        Amount = $"{ByteSize.Format(_latest.Done)} of {ByteSize.Format(_latest.Total)}{speed}";
    }
}
