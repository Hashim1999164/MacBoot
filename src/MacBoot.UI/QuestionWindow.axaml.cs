using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace MacBoot.UI;

/// <summary>Asks a <see cref="Question"/>. Closing it in any other way than with the red button means no.</summary>
internal sealed partial class QuestionWindow : Window
{
    public QuestionWindow()
    {
        InitializeComponent();
        PageKeys.Enable(this);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // As if somebody had moved there with the Tab key. Then it has a frame, and everybody sees what Enter does.
        NoButton.Focus(NavigationMethod.Tab);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenQuestion(this);

    private void OnNo(object? sender, RoutedEventArgs e) => Close(false);

    private void OnYes(object? sender, RoutedEventArgs e) => Close(true);

    /// <summary>A screen reader says a window's name when it opens. Nobody should have to search for what they are asked.</summary>
    private sealed class SpokenQuestion(QuestionWindow window) : WindowAutomationPeer(window)
    {
        protected override string? GetNameCore() => (Owner.DataContext as Question)?.Spoken;
    }
}
