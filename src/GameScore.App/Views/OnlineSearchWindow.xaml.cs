using System.Windows;
using System.Windows.Input;
using GameScore.App.Helpers;
using GameScore.App.ViewModels;
using Microsoft.Win32;

namespace GameScore.App.Views;

public partial class OnlineSearchWindow : Window
{
    private readonly OnlineSearchViewModel _vm;

    public OnlineSearchWindow(OnlineSearchViewModel vm)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: true);
        _vm = vm;
        DataContext = _vm;
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            if (_vm.IsRematchMode && !string.IsNullOrWhiteSpace(_vm.Query) && _vm.SearchCommand.CanExecute(null))
            {
                _vm.SearchCommand.Execute(null);
            }
        };
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.SearchCommand.CanExecute(null))
        {
            _vm.SearchCommand.Execute(null);
        }
    }

    private void OnConfirmAddClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanConfirmAdd) return;
        _vm.ConfirmAdd();
        DialogResult = true;
        Close();
    }

    private void OnPickLocalCoverClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择本地游戏封面图片",
            Filter = "图片文件 (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _vm.SelectLocalCover(dlg.FileName);
            DialogResult = true;
            Close();
        }
    }
}
