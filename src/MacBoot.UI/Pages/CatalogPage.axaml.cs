using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MacBoot.UI.Pages;

internal sealed partial class CatalogPage : UserControl
{
    public CatalogPage() => InitializeComponent();

    private MainWindow Window => (MainWindow)TopLevel.GetTopLevel(this)!;

    private CatalogModel Model => (CatalogModel)DataContext!;

    private async void OnTryAgain(object? sender, RoutedEventArgs e) => await Model.LoadAsync();

    private async void OnDownload(object? sender, RoutedEventArgs e) => await Window.Model.DownloadAsync(((InstallerOffer)((Control)sender!).DataContext!).Installer);

    private void OnToggleAll(object? sender, RoutedEventArgs e) => Model.ToggleAll();

    private async void OnChooseFolder(object? sender, RoutedEventArgs e) => await Window.ChooseFolderAsync();

    private async void OnBack(object? sender, RoutedEventArgs e) => await Window.Model.StartOverAsync();
}
