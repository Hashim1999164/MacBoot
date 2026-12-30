using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace MacBoot.UI;

/// <param name="openWindow">Makes the main window. Null in tests, which open their own.</param>
internal sealed partial class App(Func<MainWindow>? openWindow = null) : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = openWindow?.Invoke();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
