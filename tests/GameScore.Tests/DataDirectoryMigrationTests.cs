using GameScore.Core.Models;
using GameScore.Infrastructure.Data;
using GameScore.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace GameScore.Tests;

public class DataDirectoryMigrationTests
{
    [Fact]
    public void ValidateTargetDirectory_RejectsSameParentOrSubdirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"gs_val_{Guid.NewGuid():N}");
        var sub = Path.Combine(root, "sub");
        Directory.CreateDirectory(sub);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                DataDirectoryMigrationService.ValidateTargetDirectory(root, root));
            Assert.Throws<InvalidOperationException>(() =>
                DataDirectoryMigrationService.ValidateTargetDirectory(root, sub));
            Assert.Throws<InvalidOperationException>(() =>
                DataDirectoryMigrationService.ValidateTargetDirectory(sub, root));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task MigrateAndSwitchAsync_CopiesFilesRewritesCoverPathsAndPreservesUnrelatedFiles()
    {
        var src = Path.Combine(Path.GetTempPath(), $"gs_mig_src_{Guid.NewGuid():N}");
        var dst = Path.Combine(Path.GetTempPath(), $"gs_mig_dst_{Guid.NewGuid():N}");
        try
        {
            var srcCovers = Path.Combine(src, "covers");
            Directory.CreateDirectory(srcCovers);
            var oldCoverFile = Path.Combine(srcCovers, "elden.jpg");
            await File.WriteAllTextAsync(oldCoverFile, "fake-jpg");
            await File.WriteAllTextAsync(Path.Combine(src, "settings.json"), "{\"Theme\":\"Light\"}");
            await File.WriteAllTextAsync(Path.Combine(src, "unrelated.txt"), "keep-me");

            var srcDbPath = Path.Combine(src, "gamescore.db");
            var srcOpts = new DbContextOptionsBuilder<GameScoreDbContext>().UseSqlite($"Data Source={srcDbPath}").Options;
            var repo = new SqliteGameRepository(srcOpts);
            await repo.InitializeAsync();
            var listId = (await repo.GetListsAsync())[0].Id;
            await repo.AddGameAsync(new GameEntry
            {
                ListId = listId,
                Title = "艾尔登法环",
                LocalCoverPath = oldCoverFile
            });

            var result = await DataDirectoryMigrationService.MigrateAndSwitchAsync(
                src,
                dst,
                copyDataToTarget: true,
                deleteSourceAfterMigration: true,
                updatePointer: false);

            Assert.True(result.CopiedFileCount >= 3);
            Assert.Equal(1, result.UpdatedCoverPaths);
            Assert.True(result.DeletedSource);

            // Verify target DB & rewritten LocalCoverPath
            var dstDbPath = Path.Combine(dst, "gamescore.db");
            Assert.True(File.Exists(dstDbPath));
            Assert.True(File.Exists(Path.Combine(dst, "settings.json")));
            var expectedNewCover = Path.Combine(dst, "covers", "elden.jpg");
            Assert.True(File.Exists(expectedNewCover));

            var dstOpts = new DbContextOptionsBuilder<GameScoreDbContext>().UseSqlite($"Data Source={dstDbPath}").Options;
            var dstRepo = new SqliteGameRepository(dstOpts);
            var migratedGames = await dstRepo.GetGamesByListAsync(null);
            Assert.Single(migratedGames);
            Assert.Equal(expectedNewCover, migratedGames[0].LocalCoverPath);

            // Source GameScore files cleaned up, unrelated file untouched
            Assert.False(File.Exists(srcDbPath));
            Assert.False(Directory.Exists(srcCovers));
            Assert.True(File.Exists(Path.Combine(src, "unrelated.txt")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(src)) Directory.Delete(src, true);
            if (Directory.Exists(dst)) Directory.Delete(dst, true);
        }
    }
}
