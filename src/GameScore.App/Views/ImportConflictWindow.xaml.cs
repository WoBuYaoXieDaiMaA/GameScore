using System.Windows;
using GameScore.App.Helpers;
using GameScore.Core.Models;
using GameScore.Core.Services;

namespace GameScore.App.Views;

public partial class ImportConflictWindow : Window
{
    public ConflictResolutionAction ChosenAction { get; private set; } = ConflictResolutionAction.KeepExisting;
    public bool ApplyToAll => ApplyToAllCheckBox.IsChecked == true;

    public ImportConflictWindow(GameEntry existing, GameEntry imported, int currentIndex, int totalConflicts)
    {
        InitializeComponent();
        DarkWindowHelper.ApplyDarkChrome(this, resizable: false);

        ProgressBadge.Text = $"冲突 {currentIndex} / {totalConflicts}";
        SubTitleText.Text = totalConflicts > 1
            ? "你可以逐个选择，或勾选下方「对剩余所有冲突采用相同操作」一键处理。"
            : "该游戏已存在于目标榜单中，请选择要保留的版本。";

        if (totalConflicts <= 1)
            ApplyToAllCheckBox.Visibility = Visibility.Collapsed;

        PopulateCard(
            existing,
            ExistingTitleText,
            ExistingEnglishText,
            ExistingScoreText,
            ExistingPlatformText,
            ExistingOriginText,
            ExistingReviewText);

        PopulateCard(
            imported,
            ImportedTitleText,
            ImportedEnglishText,
            ImportedScoreText,
            ImportedPlatformText,
            ImportedOriginText,
            ImportedReviewText);
    }

    private static void PopulateCard(
        GameEntry g,
        System.Windows.Controls.TextBlock title,
        System.Windows.Controls.TextBlock en,
        System.Windows.Controls.TextBlock score,
        System.Windows.Controls.TextBlock platform,
        System.Windows.Controls.TextBlock origin,
        System.Windows.Controls.TextBlock review)
    {
        title.Text = g.DisplayTitleWithYear;
        en.Text = string.IsNullOrWhiteSpace(g.EnglishTitle) ? "（无英文原名）" : g.EnglishTitle;
        score.Text = $"分数：{g.DisplayScore}";
        platform.Text = $"游玩平台：{(string.IsNullOrWhiteSpace(g.PlayedPlatforms) ? "未填写" : g.PlayedPlatforms)}";
        origin.Text = string.IsNullOrWhiteSpace(g.CombinedNotes) ? "备注/原版：无" : $"备注/原版：{g.CombinedNotes}";

        var reviewParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(g.ShortReview))
            reviewParts.Add($"短评：{g.ShortReview}");
        if (!string.IsNullOrWhiteSpace(g.LongReview))
            reviewParts.Add($"长评：{g.LongReview.Length} 字");

        review.Text = reviewParts.Count > 0 ? string.Join("\n", reviewParts) : "评价：暂无短评/长评";
    }

    private void OnKeepExistingClick(object sender, RoutedEventArgs e)
    {
        ChosenAction = ConflictResolutionAction.KeepExisting;
        DialogResult = true;
        Close();
    }

    private void OnOverwriteClick(object sender, RoutedEventArgs e)
    {
        ChosenAction = ConflictResolutionAction.OverwriteWithImported;
        DialogResult = true;
        Close();
    }

    private void OnKeepBothClick(object sender, RoutedEventArgs e)
    {
        ChosenAction = ConflictResolutionAction.KeepBoth;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
