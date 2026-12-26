using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WinSpace.Core;

namespace WinSpace;

/// <summary>CPU | Memory | GPU in the panel's footer: a label, the percent and a thin bar coloured by how busy it is.</summary>
internal sealed class UsageMeters
{
    private static readonly Brush Normal = Frozen(Color.FromRgb(0x4C, 0xC2, 0xFF));
    private static readonly Brush Busy = Frozen(Color.FromRgb(0xF5, 0xB1, 0x41));
    private static readonly Brush High = Frozen(Color.FromRgb(0xF0, 0x4E, 0x4E));
    private const double BarWidth = 44;

    private readonly Panel _row;
    private readonly (TextBlock Value, Rectangle Fill, FrameworkElement Box) _cpu, _memory, _gpu;

    public UsageMeters(Panel row)
    {
        _row = row;
        _cpu = Meter("CPU");
        Divider();
        _memory = Meter("Memory");
        Divider();
        _gpu = Meter("GPU");
    }

    public void Show(UsageSample s)
    {
        Set(_cpu, s.Cpu, SystemUsage.Percent(s.Cpu));
        Set(_memory, s.MemoryPercent, $"{SystemUsage.Percent(s.MemoryPercent)}  {SystemUsage.MemoryShort(s.MemoryUsed, s.MemoryTotal)}");
        _memory.Box.ToolTip = $"Memory in use: {SystemUsage.Memory(s.MemoryUsed, s.MemoryTotal)}";
        if (s.Gpu is { } g) Set(_gpu, g, SystemUsage.Percent(g));
        else Set(_gpu, 0, "–");
        _row.ToolTip = SystemUsage.Describe(s);
    }

    private static void Set((TextBlock Value, Rectangle Fill, FrameworkElement Box) m, double percent, string text)
    {
        m.Value.Text = text;
        m.Fill.Width = BarWidth * System.Math.Clamp(percent, 0, 100) / 100;
        m.Fill.Fill = SystemUsage.Level(percent) switch { UsageLevel.High => High, UsageLevel.Busy => Busy, _ => Normal };
    }

    private (TextBlock, Rectangle, FrameworkElement) Meter(string name)
    {
        var subtle = (Brush)Application.Current.FindResource("SubtleTextBrush");
        var label = new TextBlock { Text = name, FontSize = 11, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var value = new TextBlock { Text = "…", FontSize = 11, FontWeight = FontWeights.SemiBold, MinWidth = 28, VerticalAlignment = VerticalAlignment.Center };
        var track = new Grid { Width = BarWidth, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 1, 0, 0) };
        track.Children.Add(new Rectangle { Fill = (Brush)Application.Current.FindResource("StrokeBrush"), RadiusX = 2, RadiusY = 2 });
        var fill = new Rectangle { Width = 0, Fill = Normal, RadiusX = 2, RadiusY = 2, HorizontalAlignment = HorizontalAlignment.Left };
        track.Children.Add(fill);
        var box = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, value, track } };
        _row.Children.Add(box);
        return (value, fill, box);
    }

    private void Divider() => _row.Children.Add(new TextBlock
    {
        Text = "|", FontSize = 11, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
        Foreground = (Brush)Application.Current.FindResource("StrokeBrush"),
    });

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
