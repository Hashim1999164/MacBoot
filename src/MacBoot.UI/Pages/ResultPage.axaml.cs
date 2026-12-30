using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MacBoot.UI.Pages;

internal sealed partial class ResultPage : UserControl
{
    public ResultPage() => InitializeComponent();

    private MainWindow Window => (MainWindow)TopLevel.GetTopLevel(this)!;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LogsButton.IsEnabled = Window.HasLog;
    }

    private async void OnViewLogs(object? sender, RoutedEventArgs e) => await Window.ViewLogsAsync();

    private async void OnBack(object? sender, RoutedEventArgs e) => await ((MainModel)Window.DataContext!).StartOverAsync();

    private async void OnEject(object? sender, RoutedEventArgs e) => await ((ResultModel)DataContext!).EjectAsync();
}
