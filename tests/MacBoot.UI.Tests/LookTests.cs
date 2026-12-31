using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace MacBoot.UI.Tests;

/// <summary>
/// How everything looks, on every page, in both themes, from 100% to 200% and in the smallest window. To see it yourself, set
/// MACBOOT_PICTURES to a folder and run these tests.
/// </summary>
public class LookTests
{
    private static readonly Size Smallest = new(480, 500);

    [AvaloniaTheory]
    [InlineData("Light", 1, false)]
    [InlineData("Dark", 1, false)]
    [InlineData("Light", 1.25, true)]
    [InlineData("Dark", 1.5, true)]
    [InlineData("Light", 2, true)]
    public async Task Every_page_can_be_read_and_follows_the_rules(string theme, double scaling, bool isSmall)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var stops = new List<string>();
        await Tour.RunAsync(Look, isSmall ? (Smallest.Width, Smallest.Height) : null);
        Assert.Equal(21, stops.Distinct().Count());

        void Look(string name, Window window)
        {
            stops.Add(name);
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame()!;
            if (Environment.GetEnvironmentVariable("MACBOOT_PICTURES") is { Length: > 0 } folder)
            {
                frame.Save(Path.Combine(folder, $"{theme}-{100 * scaling}-{stops.Count:00}-{name}.png"), new PngBitmapEncoderOptions());
            }

            foreach (var visual in Screen.Everything(window))
            {
                switch (visual)
                {
                    case TextBlock { Text.Length: > 0 } text:
                        CheckText(text, window, name);
                        break;
                    case Border border:
                        CheckBox(border.CornerRadius, border.BoxShadow, border.Background, border.BorderBrush, name);
                        break;
                    case ContentPresenter box:
                        CheckBox(box.CornerRadius, box.BoxShadow, box.Background, box.BorderBrush, name);
                        break;
                }

                if (visual is Control { Focusable: true, IsEffectivelyEnabled: true } control and not Window)
                {
                    Assert.False(string.IsNullOrWhiteSpace(Screen.NameOf(control)), $"{name}: a screen reader has no words for {control}");
                }
            }
        }
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task Whatever_the_keyboard_is_on_has_a_frame(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var seen = new HashSet<string>();
        await Tour.RunAsync((page, window) =>
        {
            if (page == "list")
            {
                // The entries have no space between them, so their frames are inside.
                Screen.Everything(window).OfType<DriveBox>().Single().Focus(NavigationMethod.Tab);
                Press(window, PhysicalKey.ArrowDown);
                Assert.Null(Screen.MissingFrame(window, outside: -1));
                return;
            }

            // A question has the focus where it should be from the start.
            if (window is not QuestionWindow)
            {
                Press(window, PhysicalKey.Tab);
            }

            var (first, focused) = (Focus(window), Focus(window));
            do
            {
                Assert.True(Screen.MissingFrame(window) is null, $"{page}: {Screen.MissingFrame(window)}");
                var name = Screen.NameOf(focused)!;
                if (!name.StartsWith("Save in ", StringComparison.Ordinal))
                {
                    seen.Add(name);
                }

                Press(window, PhysicalKey.Tab);
                focused = Focus(window);
            }
            while (focused != first);
        });
        string[] all = ["View logs", "Look for USB drives again", "USB device", "Select .pkg file", "macOS Test 12.7.4", "Create Installer", "Cancel", "Erase and Continue",
            "Cancel operation", "Keep Going", "Stop", "View Logs", "Create Another", "Eject USB", "Back",
            "Download from Apple", "Try Again", "Show older versions", "Pause", "Continue", .. Tour.Offers];
        Assert.Equal(all.Order(StringComparer.Ordinal), seen.Order(StringComparer.Ordinal));

        static void Press(Window window, PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        static Control Focus(Window window)
        {
            if (window.FocusManager?.GetFocusedElement() is not Control)
            {
                Press(window, PhysicalKey.Tab);
            }

            return Assert.IsAssignableFrom<Control>(window.FocusManager?.GetFocusedElement());
        }
    }

    [AvaloniaFact]
    public void Every_icon_fills_its_frame_and_stays_inside()
    {
        // Lucide draws in a square of 24 with lines 2 wide.
        var icons = Application.Current!.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .SelectMany(resources => resources.Keys.OfType<string>().Where(key => key.StartsWith("Icon.", StringComparison.Ordinal)).Select(key => (Name: key, Drawing: (Geometry)resources[key]!)))
            .ToList();
        Assert.True(icons.Count >= 12, $"There are only {icons.Count} icons.");
        Assert.All(icons, icon =>
        {
            var bounds = icon.Drawing.Bounds;
            Assert.True(new Rect(1, 1, 22, 22).Contains(bounds) && Math.Max(bounds.Width, bounds.Height) >= 11, $"{icon.Name} is drawn in {bounds}");
        });
    }

    private static void CheckText(TextBlock text, Window window, string page)
    {
        var where = $"{page}, \"{text.Text}\"";
        Assert.True(text.FontFamily.Name == "Segoe UI", $"{where} is in {text.FontFamily.Name}");
        Assert.True(text.FontSize is >= 12 and <= 20, $"{where} has the size {text.FontSize}");

        // It has room, or it ends with "…". And nothing sticks out at the sides. Linux has no Segoe UI, and the font it takes instead is wider. There
        // it would say nothing about MacBoot, which only runs on Windows.
        if (!OperatingSystem.IsLinux())
        {
            var layout = text.TextLayout;
            Assert.True(text.TextTrimming != TextTrimming.None || layout.Width <= text.Bounds.Width + 1, $"{where} is cut off");
            Assert.True(layout.Height <= text.Bounds.Height + 1, $"{where} is cut off at the bottom");
            var left = text.TranslatePoint(default, window)!.Value.X;
            Assert.True(left >= 0 && left + text.Bounds.Width <= window.ClientSize.Width + 0.5, $"{where} sticks out of the window");
        }

        // The contrast that the Web Content Accessibility Guidelines ask for. They leave out what's disabled.
        if (text.IsEffectivelyEnabled)
        {
            var contrast = Contrast(ColorOf(TextElement.GetForeground(text)!), Behind(text));
            Assert.True(contrast >= 4.5, $"{where} has a contrast of only {contrast:0.0}");
        }
    }

    private static void CheckBox(CornerRadius radius, BoxShadows shadow, IBrush? background, IBrush? border, string page)
    {
        Assert.True(Math.Max(Math.Max(radius.TopLeft, radius.TopRight), Math.Max(radius.BottomLeft, radius.BottomRight)) <= 8, $"{page}: a corner has the radius {radius}");
        Assert.True(shadow.Count == 0 || shadow == default, $"{page}: there's a shadow");
        Assert.All(new[] { background, border }, brush => Assert.True(brush is null or ISolidColorBrush, $"{page}: there's a {brush}"));
    }

    private static Color Behind(Visual visual)
    {
        foreach (var parent in visual.GetVisualAncestors())
        {
            var brush = parent switch
            {
                Border border => border.Background,
                ContentPresenter box => box.Background,
                Panel panel => panel.Background,
                _ => null,
            };
            if (brush is ISolidColorBrush { Color.A: 255 } solid)
            {
                return solid.Color;
            }
        }

        throw new InvalidOperationException("Nothing is behind it.");
    }

    private static Color ColorOf(IBrush brush) => ((ISolidColorBrush)brush).Color;

    private static double Contrast(Color one, Color other)
    {
        var (a, b) = (Brightness(one), Brightness(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

        static double Brightness(Color color) => (0.2126 * Part(color.R)) + (0.7152 * Part(color.G)) + (0.0722 * Part(color.B));
        static double Part(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }
}
