using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace GameScore.App.Views;

public class ExpandableIconButton : Button
{
    private Border? _labelHost;
    private TextBlock? _labelBlock;

    public static readonly DependencyProperty LabelTextProperty =
        DependencyProperty.Register(nameof(LabelText), typeof(string), typeof(ExpandableIconButton), new PropertyMetadata(string.Empty));

    public string LabelText
    {
        get => (string)GetValue(LabelTextProperty);
        set => SetValue(LabelTextProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _labelHost = GetTemplateChild("PART_LabelHost") as Border;
        _labelBlock = GetTemplateChild("PART_LabelBlock") as TextBlock;
    }

    protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        AnimateExpand(expand: true);
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        AnimateExpand(expand: false);
    }

    private void AnimateExpand(bool expand)
    {
        if (_labelHost is null || _labelBlock is null) return;

        double targetWidth = 0;
        if (expand)
        {
            _labelBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            targetWidth = Math.Ceiling(_labelBlock.DesiredSize.Width) + 12;
        }

        var ease = new CubicEase { EasingMode = expand ? EasingMode.EaseOut : EasingMode.EaseInOut };
        var widthDuration = TimeSpan.FromMilliseconds(expand ? 220 : 180);
        var opacityDuration = TimeSpan.FromMilliseconds(expand ? 200 : 120);

        _labelHost.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, widthDuration) { EasingFunction = ease });
        _labelHost.BeginAnimation(OpacityProperty, new DoubleAnimation(expand ? 1.0 : 0.0, opacityDuration) { EasingFunction = ease });
    }
}
