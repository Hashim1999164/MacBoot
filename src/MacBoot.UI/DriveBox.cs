using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace MacBoot.UI;

/// <summary>
/// The list of drives. An ordinary drop-down list switches to another entry when somebody presses an arrow key or a letter, or
/// turns the mouse wheel over it, without opening. What's chosen here gets erased, so this one only changes while it's open.
/// </summary>
internal sealed class DriveBox : ComboBox
{
    private bool _usesKeyboard;

    public DriveBox()
    {
        IsTextSearchEnabled = false;
        AddHandler(KeyDownEvent, (_, _) => _usesKeyboard = true, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => _usesKeyboard = false, RoutingStrategies.Tunnel);
        DropDownClosed += (_, _) =>
        {
            // The box already has the focus back. But Avalonia only draws the frame when a key has moved the focus.
            if (_usesKeyboard)
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
                Focus(NavigationMethod.Directional);
            }
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsDropDownOpen && e.Key is Key.Up or Key.Down)
        {
            SetCurrentValue(IsDropDownOpenProperty, true);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (IsDropDownOpen)
        {
            base.OnPointerWheelChanged(e);
        }
    }
}
