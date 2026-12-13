using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameScore.Core.Services;

namespace GameScore.App.Views;

public partial class RichLongReviewEditor : UserControl
{
    public static readonly DependencyProperty DocumentContentProperty =
        DependencyProperty.Register(
            nameof(DocumentContent),
            typeof(string),
            typeof(RichLongReviewEditor),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnDocumentContentChanged));

    public static readonly DependencyProperty EditorPaddingProperty =
        DependencyProperty.Register(
            nameof(EditorPadding),
            typeof(Thickness),
            typeof(RichLongReviewEditor),
            new PropertyMetadata(new Thickness(12, 10, 12, 10), OnEditorPaddingChanged));

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(
            nameof(Placeholder),
            typeof(string),
            typeof(RichLongReviewEditor),
            new PropertyMetadata("写下深度长评...", (d, e) =>
            {
                if (d is RichLongReviewEditor ed)
                    ed.PlaceholderText.Text = e.NewValue as string ?? string.Empty;
            }));

    public static readonly DependencyProperty SaveCommandProperty =
        DependencyProperty.Register(nameof(SaveCommand), typeof(ICommand), typeof(RichLongReviewEditor));

    public static readonly DependencyProperty EscapeCommandProperty =
        DependencyProperty.Register(nameof(EscapeCommand), typeof(ICommand), typeof(RichLongReviewEditor));

    public string DocumentContent
    {
        get => (string)GetValue(DocumentContentProperty);
        set => SetValue(DocumentContentProperty, value);
    }

    public Thickness EditorPadding
    {
        get => (Thickness)GetValue(EditorPaddingProperty);
        set => SetValue(EditorPaddingProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public ICommand? SaveCommand
    {
        get => (ICommand?)GetValue(SaveCommandProperty);
        set => SetValue(SaveCommandProperty, value);
    }

    public ICommand? EscapeCommand
    {
        get => (ICommand?)GetValue(EscapeCommandProperty);
        set => SetValue(EscapeCommandProperty, value);
    }

    private bool _isLoadingContent;
    private bool _isSyncingToProperty;
    private bool _isUpdatingToolbar;
    private bool _isImeComposing;
    private string _lastSerialized = string.Empty;

    public RichLongReviewEditor()
    {
        InitializeComponent();

        // Hide placeholder smoothly during Chinese/CJK IME composition
        TextCompositionManager.AddPreviewTextInputStartHandler(EditorBox, (_, _) =>
        {
            _isImeComposing = true;
            UpdatePlaceholderVisibility();
        });
        TextCompositionManager.AddPreviewTextInputUpdateHandler(EditorBox, (_, e) =>
        {
            _isImeComposing = !string.IsNullOrEmpty(e.TextComposition?.CompositionText);
            UpdatePlaceholderVisibility();
        });
        TextCompositionManager.AddPreviewTextInputHandler(EditorBox, (_, _) =>
        {
            _isImeComposing = false;
            UpdatePlaceholderVisibility();
        });

        Loaded += (_, _) =>
        {
            if (EditorBox.Document.Blocks.Count == 0)
                LoadContentIntoEditor(DocumentContent);
            UpdateToolbarState();
            UpdatePlaceholderVisibility();
        };
    }

    public void FocusEditor(bool moveCaretToEnd = false)
    {
        EditorBox.Focus();
        if (moveCaretToEnd)
            EditorBox.CaretPosition = EditorBox.Document.ContentEnd;
    }

    private static void OnEditorPaddingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RichLongReviewEditor ed && e.NewValue is Thickness t)
        {
            ed.EditorBox.Padding = t;
            ed.PlaceholderText.Margin = new Thickness(t.Left + 6, t.Top + 2, 0, 0);
        }
    }

    private static void OnDocumentContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichLongReviewEditor ed) return;
        if (ed._isSyncingToProperty) return;

        var incoming = e.NewValue as string ?? string.Empty;
        if (string.Equals(incoming, ed._lastSerialized, StringComparison.Ordinal))
            return;

        ed.LoadContentIntoEditor(incoming);
    }

    // ==================== Serialization & Loading ====================

    private void LoadContentIntoEditor(string? raw)
    {
        _isLoadingContent = true;
        try
        {
            var model = RichReviewSerializer.Parse(raw);
            var flow = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 14
            };

            if (model.Blocks.Count == 0)
            {
                var emptyP = new Paragraph();
                ApplyParagraphVisuals(emptyP, "p");
                flow.Blocks.Add(emptyP);
            }
            else
            {
                foreach (var block in model.Blocks)
                {
                    var p = new Paragraph();
                    var blockType = NormalizeBlockType(block.Type);
                    ApplyParagraphVisuals(p, blockType);

                    foreach (var runModel in block.Runs)
                    {
                        var run = new Run(runModel.Text);
                        if (runModel.Bold)
                            run.FontWeight = FontWeights.Bold;
                        if (runModel.Italic)
                            run.FontStyle = FontStyles.Italic;
                        if (runModel.Underline)
                            run.TextDecorations = TextDecorations.Underline;
                        if (runModel.FontSize.HasValue && runModel.FontSize.Value >= 10 && runModel.FontSize.Value <= 48)
                            run.FontSize = runModel.FontSize.Value;
                        if (!string.IsNullOrWhiteSpace(runModel.Color) && TryParseColorBrush(runModel.Color, out var brush))
                            run.Foreground = brush;

                        p.Inlines.Add(run);
                    }

                    flow.Blocks.Add(p);
                }
            }

            EditorBox.Document = flow;
            _lastSerialized = raw ?? string.Empty;
            UpdatePlaceholderVisibility();
            UpdateToolbarState();
        }
        finally
        {
            _isLoadingContent = false;
        }
    }

    private string SerializeEditorDocument()
    {
        var model = new RichReviewDocument();
        Color? defaultFg = (EditorBox.Foreground as SolidColorBrush)?.Color;

        foreach (var block in EditorBox.Document.Blocks)
        {
            if (block is not Paragraph p) continue;
            var blockType = NormalizeBlockType(p.Tag as string);
            double defaultSize = RichReviewSerializer.GetDefaultFontSizeForBlock(blockType);
            bool blockIsBoldHeading = blockType is "h1" or "h2" or "h3";
            bool blockIsQuote = blockType == "quote";

            var richBlock = new RichReviewBlock { Type = blockType };
            ExtractRunsFromInlines(p.Inlines, richBlock.Runs, defaultSize, blockIsBoldHeading, blockIsQuote, defaultFg);
            model.Blocks.Add(richBlock);
        }

        return RichReviewSerializer.Serialize(model);
    }

    private static void ExtractRunsFromInlines(
        InlineCollection inlines,
        List<RichReviewRun> target,
        double defaultBlockSize,
        bool blockIsBoldHeading,
        bool blockIsQuote,
        Color? defaultFgColor)
    {
        foreach (var inline in inlines)
        {
            if (inline is Run run)
            {
                var text = run.Text;
                if (string.IsNullOrEmpty(text)) continue;

                bool bold = run.ReadLocalValue(TextElement.FontWeightProperty) is FontWeight fw
                    ? fw >= FontWeights.SemiBold
                    : (!blockIsBoldHeading && run.FontWeight >= FontWeights.SemiBold);
                if (blockIsBoldHeading && run.ReadLocalValue(TextElement.FontWeightProperty) == DependencyProperty.UnsetValue)
                    bold = false;

                bool italic = run.ReadLocalValue(TextElement.FontStyleProperty) is FontStyle fs
                    ? fs == FontStyles.Italic
                    : (!blockIsQuote && run.FontStyle == FontStyles.Italic);
                if (blockIsQuote && run.ReadLocalValue(TextElement.FontStyleProperty) == DependencyProperty.UnsetValue)
                    italic = false;

                bool underline = HasUnderline(run);

                double? fontSize = null;
                if (run.ReadLocalValue(TextElement.FontSizeProperty) is double localSize &&
                    Math.Abs(localSize - defaultBlockSize) > 0.05)
                {
                    fontSize = Math.Round(localSize, 1);
                }

                string? colorHex = null;
                if (run.ReadLocalValue(TextElement.ForegroundProperty) is SolidColorBrush scb &&
                    (!defaultFgColor.HasValue || scb.Color != defaultFgColor.Value))
                {
                    colorHex = $"#{scb.Color.R:X2}{scb.Color.G:X2}{scb.Color.B:X2}";
                }

                // Merge adjacent identical runs to keep serialized JSON compact
                if (target.Count > 0)
                {
                    var prev = target[^1];
                    if (prev.Bold == bold &&
                        prev.Italic == italic &&
                        prev.Underline == underline &&
                        prev.FontSize == fontSize &&
                        string.Equals(prev.Color, colorHex, StringComparison.OrdinalIgnoreCase))
                    {
                        prev.Text += text;
                        continue;
                    }
                }

                target.Add(new RichReviewRun
                {
                    Text = text,
                    Bold = bold,
                    Italic = italic,
                    Underline = underline,
                    FontSize = fontSize,
                    Color = colorHex
                });
            }
            else if (inline is Span span)
            {
                ExtractRunsFromInlines(span.Inlines, target, defaultBlockSize, blockIsBoldHeading, blockIsQuote, defaultFgColor);
            }
            else if (inline is LineBreak)
            {
                if (target.Count > 0) target[^1].Text += "\n";
                else target.Add(new RichReviewRun { Text = "\n" });
            }
        }
    }

    private void SyncEditorToDocumentContent()
    {
        if (_isLoadingContent) return;

        var serialized = SerializeEditorDocument();
        if (string.Equals(serialized, _lastSerialized, StringComparison.Ordinal))
            return;

        _lastSerialized = serialized;
        _isSyncingToProperty = true;
        try
        {
            DocumentContent = serialized;
        }
        finally
        {
            _isSyncingToProperty = false;
        }
    }

    // ==================== Formatting Actions ====================

    private void OnBlockStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingToolbar || _isLoadingContent) return;
        if (BlockStyleCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string blockType)
            return;

        ApplyBlockStyleToSelection(blockType);
        EditorBox.Focus();
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    private void ApplyBlockStyleToSelection(string blockType)
    {
        var paragraphs = GetSelectedParagraphs();
        if (paragraphs.Count == 0)
        {
            if (EditorBox.CaretPosition.Paragraph is Paragraph p)
                paragraphs.Add(p);
        }

        foreach (var p in paragraphs)
        {
            ApplyParagraphVisuals(p, blockType);
            // Reset per-run FontSize & FontWeight overrides so heading/body switch applies cleanly
            foreach (var inline in p.Inlines)
            {
                if (inline is Run r)
                {
                    r.ClearValue(TextElement.FontSizeProperty);
                    if (blockType is "h1" or "h2" or "h3")
                        r.ClearValue(TextElement.FontWeightProperty);
                    if (blockType == "quote")
                        r.ClearValue(TextElement.FontStyleProperty);
                }
            }
        }
    }

    private void OnFontSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingToolbar || _isLoadingContent) return;
        if (FontSizeCombo.SelectedItem is not ComboBoxItem item ||
            !double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
            return;

        EditorBox.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, size);
        EditorBox.Focus();
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    private void OnBoldClick(object sender, RoutedEventArgs e)
    {
        ToggleBold();
        EditorBox.Focus();
    }

    private void OnItalicClick(object sender, RoutedEventArgs e)
    {
        ToggleItalic();
        EditorBox.Focus();
    }

    private void OnUnderlineClick(object sender, RoutedEventArgs e)
    {
        ToggleUnderline();
        EditorBox.Focus();
    }

    private void ToggleBold()
    {
        var current = EditorBox.Selection.GetPropertyValue(TextElement.FontWeightProperty);
        bool isBold = current is FontWeight fw && fw >= FontWeights.SemiBold;
        EditorBox.Selection.ApplyPropertyValue(
            TextElement.FontWeightProperty,
            isBold ? FontWeights.Normal : FontWeights.Bold);
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    private void ToggleItalic()
    {
        var current = EditorBox.Selection.GetPropertyValue(TextElement.FontStyleProperty);
        bool isItalic = current is FontStyle fs && fs == FontStyles.Italic;
        EditorBox.Selection.ApplyPropertyValue(
            TextElement.FontStyleProperty,
            isItalic ? FontStyles.Normal : FontStyles.Italic);
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    private void ToggleUnderline()
    {
        var current = EditorBox.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
        bool isUnderlined = current is TextDecorationCollection tdc &&
                            tdc.Any(d => d.Location == TextDecorationLocation.Underline);
        EditorBox.Selection.ApplyPropertyValue(
            Inline.TextDecorationsProperty,
            isUnderlined ? new TextDecorationCollection() : TextDecorations.Underline);
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    private void OnToggleColorPopupClick(object sender, RoutedEventArgs e)
    {
        ColorPopup.IsOpen = !ColorPopup.IsOpen;
    }

    private void OnPickColorClick(object sender, RoutedEventArgs e)
    {
        ColorPopup.IsOpen = false;
        if (sender is not Button btn) return;
        var hex = btn.Tag as string;

        if (string.IsNullOrWhiteSpace(hex))
        {
            // Restore default theme text color (stripped to null during serialization so it tracks Dark/Light theme)
            EditorBox.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, EditorBox.Foreground);
            CurrentColorBar.SetResourceReference(Border.BackgroundProperty, "TextPrimaryBrush");
        }
        else if (TryParseColorBrush(hex, out var brush))
        {
            EditorBox.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush);
            CurrentColorBar.Background = brush;
        }

        EditorBox.Focus();
        SyncEditorToDocumentContent();
        UpdateToolbarState();
    }

    // ==================== Editor Events & Shortcuts ====================

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoadingContent) return;
        UpdatePlaceholderVisibility();
        SyncEditorToDocumentContent();
    }

    private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_isLoadingContent) return;
        UpdateToolbarState();
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && EscapeCommand is not null && EscapeCommand.CanExecute(null))
        {
            e.Handled = true;
            EscapeCommand.Execute(null);
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.S:
                    e.Handled = true;
                    SyncEditorToDocumentContent();
                    if (SaveCommand is not null && SaveCommand.CanExecute(null))
                        SaveCommand.Execute(null);
                    return;
                case Key.B:
                    e.Handled = true;
                    ToggleBold();
                    return;
                case Key.I:
                    e.Handled = true;
                    ToggleItalic();
                    return;
                case Key.U:
                    e.Handled = true;
                    ToggleUnderline();
                    return;
            }
        }

        // Pressing Enter at the end of a heading automatically resets the new line to Body ("p")
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            var curPara = EditorBox.CaretPosition.Paragraph;
            var curType = NormalizeBlockType(curPara?.Tag as string);
            if (curPara is not null && curType is "h1" or "h2" or "h3")
            {
                Dispatcher.InvokeAsync(() =>
                {
                    var nextPara = EditorBox.CaretPosition.Paragraph;
                    if (nextPara is not null && nextPara != curPara)
                    {
                        var text = new TextRange(nextPara.ContentStart, nextPara.ContentEnd).Text;
                        if (string.IsNullOrEmpty(text))
                        {
                            ApplyParagraphVisuals(nextPara, "p");
                            UpdateToolbarState();
                            SyncEditorToDocumentContent();
                        }
                    }
                }, DispatcherPriority.Input);
            }
        }
    }

    // ==================== Toolbar Visual Sync ====================

    private void UpdateToolbarState()
    {
        if (!IsLoaded) return;
        _isUpdatingToolbar = true;
        try
        {
            // 1. Block style
            var curPara = EditorBox.CaretPosition.Paragraph;
            var blockType = NormalizeBlockType(curPara?.Tag as string);
            BlockStyleCombo.SelectedIndex = blockType switch
            {
                "h1" => 1,
                "h2" => 2,
                "h3" => 3,
                "quote" => 4,
                _ => 0
            };

            // 2. Font size
            var sizeObj = EditorBox.Selection.GetPropertyValue(TextElement.FontSizeProperty);
            double currentSize = sizeObj is double d
                ? d
                : RichReviewSerializer.GetDefaultFontSizeForBlock(blockType);
            SelectClosestFontSize(currentSize);

            // 3. Bold / Italic / Underline active pills
            var fwObj = EditorBox.Selection.GetPropertyValue(TextElement.FontWeightProperty);
            bool isBold = fwObj is FontWeight fw && fw >= FontWeights.SemiBold;
            SetToggleActive(BoldBtn, isBold);

            var fsObj = EditorBox.Selection.GetPropertyValue(TextElement.FontStyleProperty);
            bool isItalic = fsObj is FontStyle fs && fs == FontStyles.Italic;
            SetToggleActive(ItalicBtn, isItalic);

            var tdObj = EditorBox.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
            bool isUnder = tdObj is TextDecorationCollection tdc &&
                           tdc.Any(x => x.Location == TextDecorationLocation.Underline);
            SetToggleActive(UnderlineBtn, isUnder);

            // 4. Current text color indicator bar
            var fgObj = EditorBox.Selection.GetPropertyValue(TextElement.ForegroundProperty);
            var defaultFg = (EditorBox.Foreground as SolidColorBrush)?.Color;
            if (fgObj is SolidColorBrush scb && (!defaultFg.HasValue || scb.Color != defaultFg.Value))
            {
                CurrentColorBar.Background = scb;
            }
            else
            {
                CurrentColorBar.SetResourceReference(Border.BackgroundProperty, "TextPrimaryBrush");
            }
        }
        finally
        {
            _isUpdatingToolbar = false;
        }
    }

    private void SelectClosestFontSize(double size)
    {
        int bestIdx = 2; // 14
        double bestDiff = double.MaxValue;
        for (int i = 0; i < FontSizeCombo.Items.Count; i++)
        {
            if (FontSizeCombo.Items[i] is ComboBoxItem item &&
                double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            {
                var diff = Math.Abs(val - size);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = i;
                }
            }
        }
        FontSizeCombo.SelectedIndex = bestIdx;
    }

    private static void SetToggleActive(Button btn, bool active)
    {
        if (active)
        {
            btn.SetResourceReference(BackgroundProperty, "AccentSoftBgBrush");
            btn.SetResourceReference(ForegroundProperty, "AccentSoftFgBrush");
            btn.SetResourceReference(BorderBrushProperty, "AccentBrush");
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
        }
    }

    private void UpdatePlaceholderVisibility()
    {
        if (_isImeComposing)
        {
            PlaceholderText.Visibility = Visibility.Collapsed;
            return;
        }

        bool isEmpty = true;
        foreach (var b in EditorBox.Document.Blocks)
        {
            if (b is Paragraph p)
            {
                var text = new TextRange(p.ContentStart, p.ContentEnd).Text;
                if (!string.IsNullOrEmpty(text))
                {
                    isEmpty = false;
                    break;
                }
            }
        }

        PlaceholderText.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private List<Paragraph> GetSelectedParagraphs()
    {
        var result = new List<Paragraph>();
        var startPara = EditorBox.Selection.Start.Paragraph;
        var endPara = EditorBox.Selection.End.Paragraph;
        if (startPara is null) return result;

        var current = startPara;
        while (current is not null)
        {
            result.Add(current);
            if (current == endPara) break;
            current = current.NextBlock as Paragraph;
        }
        return result;
    }

    private static void ApplyParagraphVisuals(Paragraph p, string blockType)
    {
        p.Tag = blockType;
        p.ClearValue(Block.BorderBrushProperty);
        p.ClearValue(Block.BorderThicknessProperty);
        p.ClearValue(Block.PaddingProperty);
        p.ClearValue(TextElement.ForegroundProperty);
        p.LineHeight = double.NaN;

        switch (blockType)
        {
            case "h1":
                p.FontSize = 22;
                p.FontWeight = FontWeights.Bold;
                p.FontStyle = FontStyles.Normal;
                p.Margin = new Thickness(0, 10, 0, 6);
                break;
            case "h2":
                p.FontSize = 18;
                p.FontWeight = FontWeights.Bold;
                p.FontStyle = FontStyles.Normal;
                p.Margin = new Thickness(0, 8, 0, 5);
                break;
            case "h3":
                p.FontSize = 15.5;
                p.FontWeight = FontWeights.SemiBold;
                p.FontStyle = FontStyles.Normal;
                p.Margin = new Thickness(0, 6, 0, 4);
                break;
            case "quote":
                p.FontSize = 13.5;
                p.FontWeight = FontWeights.Normal;
                p.FontStyle = FontStyles.Italic;
                p.BorderThickness = new Thickness(3, 0, 0, 0);
                p.Padding = new Thickness(11, 3, 4, 3);
                p.Margin = new Thickness(0, 5, 0, 7);
                p.SetResourceReference(Block.BorderBrushProperty, "AccentBrush");
                p.SetResourceReference(TextElement.ForegroundProperty, "TextSecondaryBrush");
                break;
            default:
                p.FontSize = 14;
                p.FontWeight = FontWeights.Normal;
                p.FontStyle = FontStyles.Normal;
                p.Margin = new Thickness(0, 0, 0, 6);
                break;
        }
    }

    private static string NormalizeBlockType(string? type) => type switch
    {
        "h1" or "h2" or "h3" or "quote" => type,
        _ => "p"
    };

    private static bool HasUnderline(Run run)
    {
        if (run.TextDecorations is null) return false;
        foreach (var d in run.TextDecorations)
        {
            if (d.Location == TextDecorationLocation.Underline)
                return true;
        }
        return false;
    }

    private static bool TryParseColorBrush(string hex, out SolidColorBrush brush)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c)
            {
                brush = new SolidColorBrush(c);
                brush.Freeze();
                return true;
            }
        }
        catch
        {
            // Ignore malformed color string
        }

        brush = Brushes.Transparent;
        return false;
    }
}
