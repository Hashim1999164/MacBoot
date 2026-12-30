using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MacBoot.UI.Pages;

internal sealed partial class WorkingPage : UserControl
{
    public WorkingPage() => InitializeComponent();

    private async void OnCancel(object? sender, RoutedEventArgs e) => await ((MainWindow)TopLevel.GetTopLevel(this)!).CancelAsync();
}
