using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GameScore.App.Views;

/// <summary>
/// High-performance fixed-tile VirtualizingWrapPanel so switching to Grid View only realizes
/// visible cards in the viewport instead of building all 100+ cover cards in one frame.
/// </summary>
public class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(180.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.Register(nameof(ItemHeight), typeof(double), typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(286.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    private Size _extent = new(0, 0);
    private Size _viewport = new(0, 0);
    private Point _offset;
    private int _columns = 1;

    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => _offset.X;
    public double VerticalOffset => _offset.Y;
    public ScrollViewer? ScrollOwner { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Accessing InternalChildren ensures ItemContainerGenerator is initialized
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        var itemsOwner = ItemsControl.GetItemsOwner(this);
        int itemCount = itemsOwner?.Items.Count ?? 0;

        double tileW = Math.Max(1.0, ItemWidth);
        double tileH = Math.Max(1.0, ItemHeight);

        double availW = double.IsInfinity(availableSize.Width) ? _viewport.Width : availableSize.Width;
        if (availW <= 0) availW = tileW;
        double availH = double.IsInfinity(availableSize.Height) ? 600.0 : availableSize.Height;

        _columns = Math.Max(1, (int)Math.Floor(availW / tileW));
        int totalRows = itemCount == 0 ? 0 : (int)Math.Ceiling((double)itemCount / _columns);

        UpdateScrollInfo(new Size(availW, availH), new Size(_columns * tileW, totalRows * tileH));

        if (itemCount == 0 || generator is null)
        {
            if (children.Count > 0)
                RemoveInternalChildRange(0, children.Count);
            return new Size(availW, Math.Min(availH, 0));
        }

        int firstVisibleRow = Math.Max(0, (int)Math.Floor(_offset.Y / tileH) - 1);
        int lastVisibleRow = Math.Min(totalRows - 1, (int)Math.Ceiling((_offset.Y + availH) / tileH) + 1);
        int firstIndex = firstVisibleRow * _columns;
        int lastIndex = Math.Min(itemCount - 1, (lastVisibleRow + 1) * _columns - 1);

        var startPos = generator.GeneratorPositionFromIndex(firstIndex);
        int childIndex = startPos.Offset == 0 ? startPos.Index : startPos.Index + 1;

        var tileSize = new Size(tileW, tileH);

        using (generator.StartAt(startPos, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            for (int itemIndex = firstIndex; itemIndex <= lastIndex; itemIndex++, childIndex++)
            {
                if (generator.GenerateNext(out bool isNewlyRealized) is not UIElement child)
                    continue;

                if (isNewlyRealized)
                {
                    if (childIndex >= children.Count)
                        AddInternalChild(child);
                    else
                        InsertInternalChild(childIndex, child);

                    generator.PrepareItemContainer(child);
                }
                else
                {
                    // Ensure container is positioned at expected childIndex
                    if (childIndex < children.Count && !ReferenceEquals(children[childIndex], child))
                    {
                        int existingIdx = children.IndexOf(child);
                        if (existingIdx >= 0)
                        {
                            RemoveInternalChildRange(existingIdx, 1);
                            if (existingIdx < childIndex) childIndex--;
                        }
                        if (childIndex >= children.Count)
                            AddInternalChild(child);
                        else
                            InsertInternalChild(childIndex, child);
                    }
                }

                child.Measure(tileSize);
            }
        }

        CleanUpItems(firstIndex, lastIndex);

        return new Size(
            double.IsInfinity(availableSize.Width) ? _extent.Width : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? _extent.Height : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        if (generator is null) return finalSize;

        double tileW = Math.Max(1.0, ItemWidth);
        double tileH = Math.Max(1.0, ItemHeight);
        int cols = Math.Max(1, _columns);

        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            int itemIndex = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (itemIndex < 0) continue;

            int row = itemIndex / cols;
            int col = itemIndex % cols;
            double x = col * tileW - _offset.X;
            double y = row * tileH - _offset.Y;

            child.Arrange(new Rect(x, y, tileW, tileH));
        }

        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                _offset = new Point(0, 0);
                ScrollOwner?.InvalidateScrollInfo();
                break;
        }
    }

    private void CleanUpItems(int minDesiredGenerated, int maxDesiredGenerated)
    {
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        if (generator is null) return;

        for (int i = children.Count - 1; i >= 0; i--)
        {
            var childGenPos = new GeneratorPosition(i, 0);
            int itemIndex = generator.IndexFromGeneratorPosition(childGenPos);
            if (itemIndex < minDesiredGenerated || itemIndex > maxDesiredGenerated)
            {
                generator.Remove(childGenPos, 1);
                RemoveInternalChildRange(i, 1);
            }
        }
    }

    private void UpdateScrollInfo(Size viewport, Size extent)
    {
        bool changed = viewport != _viewport || extent != _extent;
        _viewport = viewport;
        _extent = extent;

        double maxOffsetY = Math.Max(0, _extent.Height - _viewport.Height);
        if (_offset.Y > maxOffsetY)
        {
            _offset.Y = maxOffsetY;
            changed = true;
        }
        if (_offset.Y < 0)
        {
            _offset.Y = 0;
            changed = true;
        }

        if (changed)
            ScrollOwner?.InvalidateScrollInfo();
    }

    public void LineUp() => SetVerticalOffset(_offset.Y - 48);
    public void LineDown() => SetVerticalOffset(_offset.Y + 48);
    public void LineLeft() => SetHorizontalOffset(_offset.X - 48);
    public void LineRight() => SetHorizontalOffset(_offset.X + 48);
    public void PageUp() => SetVerticalOffset(_offset.Y - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset.Y + _viewport.Height);
    public void PageLeft() => SetHorizontalOffset(_offset.X - _viewport.Width);
    public void PageRight() => SetHorizontalOffset(_offset.X + _viewport.Width);
    public void MouseWheelUp() => SetVerticalOffset(_offset.Y - 96);
    public void MouseWheelDown() => SetVerticalOffset(_offset.Y + 96);
    public void MouseWheelLeft() => SetHorizontalOffset(_offset.X - 96);
    public void MouseWheelRight() => SetHorizontalOffset(_offset.X + 96);

    public void SetHorizontalOffset(double offset)
    {
        double clamped = Math.Clamp(offset, 0, Math.Max(0, _extent.Width - _viewport.Width));
        if (Math.Abs(clamped - _offset.X) < 0.5) return;
        _offset.X = clamped;
        InvalidateArrange();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public void SetVerticalOffset(double offset)
    {
        double clamped = Math.Clamp(offset, 0, Math.Max(0, _extent.Height - _viewport.Height));
        if (Math.Abs(clamped - _offset.Y) < 0.5) return;
        _offset.Y = clamped;
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is UIElement el && InternalChildren.Contains(el))
        {
            var idx = ItemContainerGenerator?.IndexFromGeneratorPosition(
                new GeneratorPosition(InternalChildren.IndexOf(el), 0)) ?? -1;
            if (idx >= 0)
            {
                int row = idx / Math.Max(1, _columns);
                double top = row * ItemHeight;
                double bottom = top + ItemHeight;
                if (top < _offset.Y)
                    SetVerticalOffset(top);
                else if (bottom > _offset.Y + _viewport.Height)
                    SetVerticalOffset(bottom - _viewport.Height);
            }
        }
        return rectangle;
    }
}
