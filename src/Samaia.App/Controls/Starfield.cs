using System.Windows;
using System.Windows.Media;

namespace Samaia.App.Controls;

/// <summary>
/// Lightweight animated starfield (spec 6.4): a fixed, preallocated set of stars drawn with a small palette of frozen
/// brushes, slow parallax drift and twinkle. No per-frame allocation. Driven by <see cref="Advance"/> from a RenderLoop;
/// when not advanced it simply shows the last frame (static), which is what Reduce Motion uses.
/// </summary>
public sealed class Starfield : FrameworkElement
{
    const int StarCount = 140, Levels = 8;

    struct Star { public float X, Y, Depth, Phase, Twinkle, Size; }

    readonly Star[] _stars = new Star[StarCount];
    readonly SolidColorBrush[] _brushes = new SolidColorBrush[Levels];
    double _time;

    public static readonly DependencyProperty StarBrushProperty = DependencyProperty.Register(nameof(StarBrush), typeof(SolidColorBrush), typeof(Starfield),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Starfield)d).BuildBrushes()));

    /// <summary>Drift speed multiplier; Recitation uses a slower value.</summary>
    public static readonly DependencyProperty SpeedProperty = DependencyProperty.Register(nameof(Speed), typeof(double), typeof(Starfield), new PropertyMetadata(1.0));

    public SolidColorBrush StarBrush { get => (SolidColorBrush)GetValue(StarBrushProperty); set => SetValue(StarBrushProperty, value); }
    public double Speed { get => (double)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }

    public Starfield()
    {
        IsHitTestVisible = false;
        var rnd = new Random(1979); // deterministic layout: the sky looks the same on every launch
        for (int i = 0; i < StarCount; i++)
        {
            float depth = 0.25f + 0.75f * (float)Math.Pow(rnd.NextDouble(), 2); // most stars are distant
            _stars[i] = new Star
            {
                X = (float)rnd.NextDouble(), Y = (float)rnd.NextDouble(), Depth = depth,
                Phase = (float)(rnd.NextDouble() * Math.PI * 2), Twinkle = 0.4f + (float)rnd.NextDouble() * 1.4f,
                Size = 0.5f + depth * 1.3f,
            };
        }
        BuildBrushes();
    }

    void BuildBrushes()
    {
        var c = StarBrush.Color;
        for (int i = 0; i < Levels; i++)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(255 * (0.12 + 0.88 * i / (Levels - 1))), c.R, c.G, c.B));
            b.Freeze();
            _brushes[i] = b;
        }
    }

    // Stars drift at most ~4 px/s and twinkle in 8 brightness steps, so 20 redraws/s look the same as 60 at a third of the cost.
    const double MinRedrawSeconds = 1.0 / 20;
    double _lastRedraw = double.NegativeInfinity;

    public void Advance(double seconds)
    {
        if (seconds - _lastRedraw < MinRedrawSeconds && seconds >= _lastRedraw) return;
        _lastRedraw = seconds;
        _time = seconds;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double t = _time * Speed;
        foreach (ref readonly var s in _stars.AsSpan())
        {
            double x = (s.X + t * 0.004 * s.Depth) % 1.0, y = (s.Y + t * 0.0012 * s.Depth) % 1.0;
            double tw = 0.6 + 0.4 * Math.Sin(s.Phase + t * s.Twinkle);
            int level = (int)Math.Clamp(tw * s.Depth * (Levels - 1) + 0.5, 0, Levels - 1);
            dc.DrawEllipse(_brushes[level], null, new Point(x * w, y * h), s.Size, s.Size);
        }
    }
}
