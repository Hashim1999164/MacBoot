using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacBoot.Core;

namespace MacBoot.UI;

/// <summary>The one window. It passes on what the user does to the model, and asks the questions that the model wants answered.</summary>
internal sealed partial class MainWindow : Window
{
    /// <summary>Windows reports a new drive several times within a moment: first the disk, then each volume on it.</summary>
    private readonly DispatcherTimer _drivesSettled = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _everySecond = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly MainModel _model;
    private readonly FileInfo? _log;
    private readonly Size _smallest;
    private QuestionWindow? _question;
    private bool _closeWhenDone;

    public MainWindow(MainModel model, FileInfo? log)
    {
        (DataContext, _model, _log) = (model, model, log);
        InitializeComponent();
        LogsButton.IsVisible = HasLog;
        _smallest = new Size(MinWidth, MinHeight);
        FitScreen();
        ScalingChanged += (_, _) => Dispatcher.UIThread.Post(FitScreen);
        Screens.Changed += OnScreensChanged;
        Closed += (_, _) => Screens.Changed -= OnScreensChanged;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        PageKeys.Enable(this);
        Activated += OnActivated;
        _drivesSettled.Tick += OnDrivesSettled;
        _everySecond.Tick += (_, _) => (_model.Page as ITimed)?.Tick();
        Closed += (_, _) => _everySecond.Stop();
        _model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MainModel.Page))
            {
                OnPageChanged();
            }
        };
    }

    internal MainModel Model => _model;

    internal bool HasLog => _log is not null;

    /// <summary>May be called from any thread.</summary>
    public void DrivesChanged() => Dispatcher.UIThread.Post(() =>
    {
        _drivesSettled.Stop();
        _drivesSettled.Start();
    });

    /// <param name="room">The most that the inside of a window can take up.</param>
    internal void FitInto(Size room)
    {
        (MinWidth, MinHeight) = (Math.Min(_smallest.Width, room.Width), Math.Min(_smallest.Height, room.Height));
        if (WindowState == WindowState.Normal)
        {
            (Width, Height) = (Math.Min(Width, room.Width), Math.Min(Height, room.Height));
        }

        if (_question is { } question)
        {
            (question.MaxWidth, question.MaxHeight) = (room.Width, room.Height);
        }
    }

    internal async Task CreateAsync() => await _model.CreateAsync(async (drive, installer) => await AskAsync(Question.Erase(drive, installer)));

    /// <summary>While nothing has been erased, stopping does no harm, so nobody has to confirm it.</summary>
    internal async Task CancelAsync(bool thenClose = false)
    {
        if (_model.Page is WorkingModel working && (working.IsCancelling || !working.HasBegunErasing || await AskAsync(Question.Stop)) && _model.Page == working)
        {
            _closeWhenDone = thenClose;
            await working.CancelAsync();
        }
    }

    internal async Task ChooseFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a macOS installer",
            FileTypeFilter = [new FilePickerFileType("macOS installer") { Patterns = ["*.pkg"] }],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path)
        {
            await _model.Choose.ReadInstallerAsync(path);
        }
    }

    internal async Task OpenCatalogAsync()
    {
        _model.Catalog.Folder ??= (await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads))?.TryGetLocalPath()
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await _model.OpenCatalogAsync();
    }

    internal async Task ChooseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where to save the download" });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
        {
            _model.Catalog.Folder = path;
        }
    }

    internal async Task ViewLogsAsync()
    {
        // The only file MacBoot ever opens in another program, and it wrote that one itself.
        if (_log is not null && !await Launcher.LaunchFileInfoAsync(_log))
        {
            Log.Write("Windows didn't open the log.");
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);

        // When Windows shuts down, there's no time for questions. The worker notices that the window is gone and stops.
        if (_model.Page is WorkingModel && e.CloseReason != WindowCloseReason.OSShutdown)
        {
            e.Cancel = true;
            await CancelAsync(thenClose: true);
        }
    }

    /// <summary>
    /// The first thing after the window has opened is to look for drives. And whoever comes back to it may have put a card into
    /// a card reader meanwhile, which Windows tells nobody.
    /// </summary>
    private async void OnActivated(object? sender, EventArgs e)
    {
        FocusHeading();
        await _model.LookForDrivesAsync();
    }

    /// <summary>
    /// When the window has just opened, or a page has made room for another one, nothing has the focus. A screen reader reads
    /// out whatever gets it, so that's the first heading of the page. The Tab key goes on from there. After a question, the
    /// button that led to it gets the focus back instead.
    /// </summary>
    private void FocusHeading() => Dispatcher.UIThread.Post(
        () =>
        {
            if (IsActive && FocusManager.GetFocusedElement() is null && _model.Page is not ChooseModel { Busy: not null })
            {
                PageHost.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text => text.Focusable)?.Focus();
            }
        },
        DispatcherPriority.Loaded);

    /// <summary>
    /// On a small screen at 200 %, there isn't room for the usual size. Then the windows are smaller, and their text scrolls.
    /// Somebody may also change the scaling, or move the window to another screen, while MacBoot is open.
    /// </summary>
    private void FitScreen()
    {
        const double Frame = 48; // the title bar and a little space
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            var room = screen.WorkingArea.Size.ToSize(screen.Scaling);
            FitInto(new Size(room.Width, room.Height - Frame));
        }
    }

    private void OnScreensChanged(object? sender, EventArgs e) => FitScreen();

    private async Task<bool> AskAsync(Question question)
    {
        if (_question is not null)
        {
            // The window can still be closed from the taskbar while a question is open.
            _question.Activate();
            return false;
        }

        _question = new QuestionWindow { DataContext = question };
        FitScreen();
        try
        {
            return await _question.ShowDialog<bool>(this);
        }
        finally
        {
            _question = null;
        }
    }

    private void OnPageChanged()
    {
        // The last page has a button for the log.
        LogsButton.IsVisible = HasLog && _model.Page is not ResultModel;
        _everySecond.IsEnabled = _model.Page is ITimed;

        // The job may end while the user still thinks about whether to stop it.
        _question?.Close(false);
        if (_closeWhenDone)
        {
            Close();
        }

        FocusHeading();
    }

    private async void OnDrivesSettled(object? sender, EventArgs e)
    {
        _drivesSettled.Stop();
        await _model.LookForDrivesAsync();
    }

    private async void OnViewLogs(object? sender, RoutedEventArgs e) => await ViewLogsAsync();

    private void OnDragOver(object? sender, DragEventArgs e) => e.DragEffects = FileIn(e) is null ? DragDropEffects.None : DragDropEffects.Copy;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (FileIn(e) is { } path)
        {
            await _model.Choose.ReadInstallerAsync(path);
        }
    }

    private string? FileIn(DragEventArgs e) =>
        _model.Page is ChooseModel { Busy: null } && e.DataTransfer.TryGetFiles() is [IStorageFile file] ? file.TryGetLocalPath() : null;
}
