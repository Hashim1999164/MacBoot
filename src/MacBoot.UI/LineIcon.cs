using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace MacBoot.UI;

/// <summary>One of Lucide's icons, in the colour of the text around it.</summary>
internal sealed class LineIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<LineIcon, Geometry?>(nameof(Data));

    /// <summary>Lucide draws every icon on a grid of 24 by 24, with lines that are 2 wide and round at the ends.</summary>
    private const double Grid = 24;

    static LineIcon()
    {
        AffectsRender<LineIcon>(DataProperty, TextElement.ForegroundProperty);
        WidthProperty.OverrideDefaultValue<LineIcon>(20);
        HeightProperty.OverrideDefaultValue<LineIcon>(20);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Data is { } data)
        {
            using (context.PushTransform(Matrix.CreateScale(Bounds.Width / Grid, Bounds.Height / Grid)))
            {
                context.DrawGeometry(null, new Pen(TextElement.GetForeground(this), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
            }
        }
    }
}
