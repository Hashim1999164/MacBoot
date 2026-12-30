using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace MacBoot.UI;

/// <summary>
/// Page Up and Page Down scroll a window's text, wherever the focus is. By itself, Avalonia only does that while the focus is
/// on something in the text, and some texts have nothing in them that could get it.
/// </summary>
internal static class PageKeys
{
    public static void Enable(Window window) => window.KeyDown += (_, press) =>
    {
        if (press.Key is not (Key.PageUp or Key.PageDown) || window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(text => text.IsEffectivelyVisible) is not { } text)
        {
            return;
        }

        if (press.Key == Key.PageUp)
        {
            text.PageUp();
        }
        else
        {
            text.PageDown();
        }

        press.Handled = true;
    };
}
