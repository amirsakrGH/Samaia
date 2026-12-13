using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Samaia.App.Controls;

/// <summary>Image that cross-fades (and gently scales) to a new source — the track-change cover-art transition (spec 6.6).</summary>
public sealed class CrossfadeImage : Grid
{
    readonly Image _front = new(), _back = new();

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(CrossfadeImage),
        new PropertyMetadata(null, (d, e) => ((CrossfadeImage)d).Swap((ImageSource?)e.NewValue)));
    public static readonly DependencyProperty StretchProperty = DependencyProperty.Register(nameof(Stretch), typeof(Stretch), typeof(CrossfadeImage),
        new PropertyMetadata(Stretch.UniformToFill, (d, e) => ((CrossfadeImage)d).SetStretch((Stretch)e.NewValue)));
    /// <summary>When true (Reduce Motion), the image switches instantly.</summary>
    public static readonly DependencyProperty InstantProperty = DependencyProperty.Register(nameof(Instant), typeof(bool), typeof(CrossfadeImage), new PropertyMetadata(false));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Stretch Stretch { get => (Stretch)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }
    public bool Instant { get => (bool)GetValue(InstantProperty); set => SetValue(InstantProperty, value); }

    public CrossfadeImage()
    {
        foreach (var img in new[] { _back, _front })
        {
            img.Stretch = Stretch.UniformToFill;
            // A non-square cover overflows its box; centred, it is cropped evenly (Stretch alignment pinned it to the start edge, which flips in RTL).
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.RenderTransformOrigin = new Point(0.5, 0.5);
            img.RenderTransform = new ScaleTransform(1, 1);
            Children.Add(img);
        }
    }

    void SetStretch(Stretch s) { _front.Stretch = s; _back.Stretch = s; }

    void Swap(ImageSource? next)
    {
        _front.BeginAnimation(OpacityProperty, null); // release held animation values before setting locals
        _back.BeginAnimation(OpacityProperty, null);
        _back.Source = _front.Source;
        _back.Opacity = _front.Source is null ? 0 : 1;
        _front.Source = next;
        if (Instant || !IsLoaded)
        {
            _front.Opacity = 1;
            _back.Opacity = 0;
            return;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(420);
        _front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
        _back.BeginAnimation(OpacityProperty, new DoubleAnimation(_back.Opacity, 0, d) { EasingFunction = ease });
        var scale = (ScaleTransform)_front.RenderTransform;
        var grow = new DoubleAnimation(1.04, 1, d) { EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }
}
