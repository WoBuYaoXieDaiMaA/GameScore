using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace GameScore.App.Views;

public partial class PlatformPickerControl : UserControl, INotifyPropertyChanged
{
    public static readonly DependencyProperty SelectedPlatformsProperty =
        DependencyProperty.Register(
            nameof(SelectedPlatforms),
            typeof(string),
            typeof(PlatformPickerControl),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnSelectedPlatformsChanged));

    public string SelectedPlatforms
    {
        get => (string)GetValue(SelectedPlatformsProperty);
        set => SetValue(SelectedPlatformsProperty, value);
    }

    public string DisplaySummary => string.IsNullOrWhiteSpace(SelectedPlatforms) ? "选择平台..." : SelectedPlatforms;

    private readonly ObservableCollection<PlatformOption> _options = new();
    private bool _isSyncing;

    private static readonly (string Code, string Label)[] MainstreamPlatforms =
    {
        ("PC", "PC (Windows)"),
        ("PS5", "PlayStation 5"),
        ("PS4", "PlayStation 4"),
        ("PS3", "PlayStation 3"),
        ("PS2", "PlayStation 2"),
        ("PS1", "PlayStation"),
        ("NS2", "Nintendo Switch 2"),
        ("NS", "Nintendo Switch"),
        ("XSX", "Xbox Series X|S"),
        ("XONE", "Xbox One"),
        ("XBOX360", "Xbox 360"),
        ("XBOX", "Xbox"),
        ("MOBILE", "iOS / Android"),
        ("PSP", "PlayStation Portable"),
        ("PSV", "PlayStation Vita"),
        ("3DS", "Nintendo 3DS"),
        ("NDS", "Nintendo DS"),
        ("GBA", "Game Boy Advance"),
        ("GBC", "Game Boy Color"),
        ("FC", "NES / 红白机"),
        ("SFC", "SNES / 超级任天堂"),
        ("N64", "Nintendo 64"),
        ("NGC", "Nintendo GameCube"),
        ("WII", "Nintendo Wii"),
        ("WIIU", "Nintendo Wii U"),
        ("MAC", "macOS"),
        ("LINUX", "Linux / SteamOS"),
        ("ARCADE", "街机")
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    public PlatformPickerControl()
    {
        InitializeComponent();
        foreach (var (code, label) in MainstreamPlatforms)
            _options.Add(new PlatformOption(code, label));
        PlatformItemsControl.ItemsSource = _options;
    }

    private static void OnSelectedPlatformsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PlatformPickerControl ctrl)
            ctrl.SyncFromText(e.NewValue as string ?? string.Empty);
    }

    private void SyncFromText(string text)
    {
        if (_isSyncing) return;
        _isSyncing = true;
        try
        {
            var tokens = text.Split(new[] { '&', '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var opt in _options)
                opt.IsSelected = tokens.Contains(opt.Code);

            OnPropertyChanged(nameof(DisplaySummary));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnPlatformCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncing) return;
        _isSyncing = true;
        try
        {
            var selected = _options.Where(o => o.IsSelected).Select(o => o.Code).ToList();
            SelectedPlatforms = string.Join("&", selected);
            OnPropertyChanged(nameof(DisplaySummary));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _isSyncing = true;
        try
        {
            foreach (var opt in _options)
                opt.IsSelected = false;
            SelectedPlatforms = string.Empty;
            OnPropertyChanged(nameof(DisplaySummary));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public sealed class PlatformOption : INotifyPropertyChanged
    {
        private bool _isSelected;
        public string Code { get; }
        public string Label { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public PlatformOption(string code, string label)
        {
            Code = code;
            Label = label;
        }
    }
}
