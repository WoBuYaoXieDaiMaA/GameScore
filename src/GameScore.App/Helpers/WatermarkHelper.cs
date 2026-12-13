using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GameScore.App.Helpers;

/// <summary>
/// Hides a TextBox's paired placeholder element immediately during IME composition
/// (e.g. Chinese Pinyin pre-commit text like "xiao'chou'p") as well as when Text is non-empty.
/// </summary>
public static class WatermarkHelper
{
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached(
            "Placeholder",
            typeof(UIElement),
            typeof(WatermarkHelper),
            new PropertyMetadata(null, OnPlaceholderChanged));

    private static readonly DependencyProperty IsImeComposingProperty =
        DependencyProperty.RegisterAttached(
            "IsImeComposing",
            typeof(bool),
            typeof(WatermarkHelper),
            new PropertyMetadata(false));

    public static UIElement? GetPlaceholder(DependencyObject obj) => (UIElement?)obj.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject obj, UIElement? value) => obj.SetValue(PlaceholderProperty, value);

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;

        if (e.OldValue is UIElement)
        {
            tb.TextChanged -= OnTextChanged;
            tb.LostKeyboardFocus -= OnLostFocus;
            tb.Loaded -= OnLoaded;
            TextCompositionManager.RemovePreviewTextInputStartHandler(tb, OnImeStart);
            TextCompositionManager.RemovePreviewTextInputUpdateHandler(tb, OnImeUpdate);
            TextCompositionManager.RemovePreviewTextInputHandler(tb, OnImeCommit);
        }

        if (e.NewValue is UIElement)
        {
            tb.TextChanged += OnTextChanged;
            tb.LostKeyboardFocus += OnLostFocus;
            tb.Loaded += OnLoaded;
            TextCompositionManager.AddPreviewTextInputStartHandler(tb, OnImeStart);
            TextCompositionManager.AddPreviewTextInputUpdateHandler(tb, OnImeUpdate);
            TextCompositionManager.AddPreviewTextInputHandler(tb, OnImeCommit);
            UpdateVisibility(tb);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) UpdateVisibility(tb);
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb) UpdateVisibility(tb);
    }

    private static void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.SetValue(IsImeComposingProperty, false);
            UpdateVisibility(tb);
        }
    }

    private static void OnImeStart(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.SetValue(IsImeComposingProperty, true);
            UpdateVisibility(tb);
        }
    }

    private static void OnImeUpdate(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox tb)
        {
            bool composing = !string.IsNullOrEmpty(e.TextComposition?.CompositionText) ||
                             !string.IsNullOrEmpty(e.Text);
            tb.SetValue(IsImeComposingProperty, composing);
            UpdateVisibility(tb);
        }
    }

    private static void OnImeCommit(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.SetValue(IsImeComposingProperty, false);
            UpdateVisibility(tb);
        }
    }

    private static void UpdateVisibility(TextBox tb)
    {
        var placeholder = GetPlaceholder(tb);
        if (placeholder is null) return;

        bool composing = (bool)tb.GetValue(IsImeComposingProperty);
        bool hasText = !string.IsNullOrEmpty(tb.Text);
        placeholder.Visibility = (composing || hasText) ? Visibility.Collapsed : Visibility.Visible;
    }
}
