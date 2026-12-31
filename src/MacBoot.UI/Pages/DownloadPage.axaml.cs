using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MacBoot.UI.Pages;

internal sealed partial class DownloadPage : UserControl
{
    public DownloadPage() => InitializeComponent();

    private MainModel Main => ((MainWindow)TopLevel.GetTopLevel(this)!).Model;

    private DownloadModel Model => (DownloadModel)DataContext!;

    private async void OnBack(object? sender, RoutedEventArgs e) => await Main.LeaveDownloadAsync();

    private async void OnSwitch(object? sender, RoutedEventArgs e) => await (Model.IsRunning ? Model.PauseAsync() : Main.ContinueDownloadAsync(Model));
}
