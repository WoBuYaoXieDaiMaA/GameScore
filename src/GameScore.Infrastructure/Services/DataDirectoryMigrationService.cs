using GameScore.Infrastructure.Data;
using GameScore.Infrastructure.Settings;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GameScore.Infrastructure.Services;

public sealed record DataMigrationResult(
    string OldDirectory,
    string NewDirectory,
    int CopiedFileCount,
    int UpdatedCoverPaths,
    bool DeletedSource);

public static class DataDirectoryMigrationService
{
    public static bool HasExistingDatabase(string dirPath)
    {
        if (string.IsNullOrWhiteSpace(dirPath)) return false;
        return File.Exists(Path.Combine(dirPath.Trim(), "gamescore.db"));
    }

    public static void ValidateTargetDirectory(string sourceDir, string targetDir)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
            throw new InvalidOperationException("目标目录路径不能为空。");

        var normSource = AppPaths.NormalizeDir(sourceDir);
        var normTarget = AppPaths.NormalizeDir(targetDir);

        if (string.Equals(normSource, normTarget, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("目标目录与当前数据目录相同，无需更改。");

        var sourcePrefix = normSource + Path.DirectorySeparatorChar;
        var targetPrefix = normTarget + Path.DirectorySeparatorChar;
        if (normTarget.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase) ||
            normSource.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("目标目录不能是当前数据目录的子目录或父目录，请选择独立文件夹。");
        }

        if (!AppPaths.IsDirectoryWritable(normTarget))
            throw new InvalidOperationException($"无法写入目标目录：{normTarget}\n请检查文件夹权限或选择其他路径。");
    }

    public static async Task<DataMigrationResult> MigrateAndSwitchAsync(
        string sourceDir,
        string targetDir,
        bool copyDataToTarget,
        bool deleteSourceAfterMigration,
        bool updatePointer = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        ValidateTargetDirectory(sourceDir, targetDir);

        var normSource = AppPaths.NormalizeDir(sourceDir);
        var normTarget = AppPaths.NormalizeDir(targetDir);

        return await Task.Run(async () =>
        {
            progress?.Report("正在释放数据库连接...");
            SqliteConnection.ClearAllPools();

            Directory.CreateDirectory(normTarget);
            int copiedFiles = 0;

            if (copyDataToTarget)
            {
                // 1. Copy SQLite DB & journal/wal sidecar files + settings.json
                var rootFiles = new[] { "gamescore.db", "gamescore.db-wal", "gamescore.db-shm", "settings.json" };
                foreach (var fileName in rootFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    var srcFile = Path.Combine(normSource, fileName);
                    if (!File.Exists(srcFile)) continue;

                    progress?.Report($"正在迁移 {fileName}...");
                    var dstFile = Path.Combine(normTarget, fileName);
                    File.Copy(srcFile, dstFile, overwrite: true);
                    copiedFiles++;
                }

                // 2. Copy covers folder
                var srcCovers = Path.Combine(normSource, "covers");
                var dstCovers = Path.Combine(normTarget, "covers");
                if (Directory.Exists(srcCovers))
                {
                    Directory.CreateDirectory(dstCovers);
                    var coverFiles = Directory.GetFiles(srcCovers, "*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < coverFiles.Length; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var fileName = Path.GetFileName(coverFiles[i]);
                        File.Copy(coverFiles[i], Path.Combine(dstCovers, fileName), overwrite: true);
                        copiedFiles++;

                        if (i % 10 == 0 || i == coverFiles.Length - 1)
                            progress?.Report($"正在迁移封面缓存 ({i + 1}/{coverFiles.Length})...");
                    }
                }
            }

            // 3. Rewrite LocalCoverPath in target DB so covers point cleanly to the new covers directory
            int updatedCovers = 0;
            var targetDbPath = Path.Combine(normTarget, "gamescore.db");
            var targetCoversDir = Path.Combine(normTarget, "covers");
            if (File.Exists(targetDbPath))
            {
                progress?.Report("正在更新数据库封面路径...");
                updatedCovers = await RewriteCoverPathsAsync(targetDbPath, normSource, targetCoversDir, ct);
            }

            // 4. Persist custom directory pointer
            if (updatePointer)
                AppPaths.SetCustomDataDirectory(normTarget);

            SqliteConnection.ClearAllPools();

            // 5. Optionally clean up migrated GameScore files in old folder (never touches .data_dir or unrelated files)
            bool deletedSource = false;
            if (copyDataToTarget && deleteSourceAfterMigration)
            {
                progress?.Report("正在清理原目录旧副本...");
                TryCleanupMigratedSourceFiles(normSource);
                deletedSource = true;
            }

            return new DataMigrationResult(normSource, normTarget, copiedFiles, updatedCovers, deletedSource);
        }, ct);
    }

    public static async Task<int> RewriteCoverPathsAsync(
        string dbPath,
        string oldDataDir,
        string newCoversDir,
        CancellationToken ct = default)
    {
        var options = new DbContextOptionsBuilder<GameScoreDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;

        int updated = 0;
        var oldDataNorm = AppPaths.NormalizeDir(oldDataDir);
        await using var db = new GameScoreDbContext(options);

        // Guard in case target DB hasn't been initialized yet
        try
        {
            var entries = await db.GameEntries
                .Where(g => !string.IsNullOrEmpty(g.LocalCoverPath))
                .ToListAsync(ct);

            foreach (var entry in entries)
            {
                var fileName = Path.GetFileName(entry.LocalCoverPath);
                if (string.IsNullOrWhiteSpace(fileName)) continue;

                var candidateNewPath = Path.Combine(newCoversDir, fileName);
                bool wasInsideOldDir = entry.LocalCoverPath.StartsWith(oldDataNorm, StringComparison.OrdinalIgnoreCase);
                bool existsInNewCovers = File.Exists(candidateNewPath);

                if ((wasInsideOldDir || existsInNewCovers) &&
                    !string.Equals(entry.LocalCoverPath, candidateNewPath, StringComparison.OrdinalIgnoreCase))
                {
                    entry.LocalCoverPath = candidateNewPath;
                    updated++;
                }
            }

            if (updated > 0)
                await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Ignore if DB schema differs or table does not exist yet
        }

        SqliteConnection.ClearAllPools();
        return updated;
    }

    private static void TryCleanupMigratedSourceFiles(string sourceDir)
    {
        foreach (var fileName in new[] { "gamescore.db", "gamescore.db-wal", "gamescore.db-shm", "settings.json" })
        {
            try
            {
                var p = Path.Combine(sourceDir, fileName);
                if (File.Exists(p)) File.Delete(p);
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        try
        {
            var coversDir = Path.Combine(sourceDir, "covers");
            if (Directory.Exists(coversDir))
                Directory.Delete(coversDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
