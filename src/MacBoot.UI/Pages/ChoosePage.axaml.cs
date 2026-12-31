using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace MacBoot.UI.Pages;

internal sealed partial class ChoosePage : UserControl
{
    public ChoosePage() => InitializeComponent();

    private MainWindow Window => (MainWindow)TopLevel.GetTopLevel(this)!;

    private ChooseModel Model => (ChooseModel)DataContext!;

    private async void OnRefresh(object? sender, RoutedEventArgs e) => await Model.RefreshAsync();

    /// <summary>Windows says nothing when a card is put into a card reader, so this is when MacBoot finds out.</summary>
    private async void OnListOpened(object? sender, EventArgs e) => await Model.RefreshAsync();

    private async void OnChooseFile(object? sender, RoutedEventArgs e) => await Window.ChooseFileAsync();

    private async void OnDownload(object? sender, RoutedEventArgs e) => await Window.OpenCatalogAsync();

    private async void OnCreate(object? sender, RoutedEventArgs e)
    {
        var way = CreateButton.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        await Window.CreateAsync();

        // The button couldn't be used while the question was open, so it has lost the focus. After "Cancel", it gets it back.
        CreateButton.Focus(way);
    }
}
