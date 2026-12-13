using GameScore.Core.Interfaces;
using GameScore.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace GameScore.Infrastructure.Data;

public class SqliteGameRepository : IGameRepository
{
    private readonly Func<DbContextOptions<GameScoreDbContext>> _optionsFactory;

    public SqliteGameRepository(DbContextOptions<GameScoreDbContext> options)
        : this(() => options)
    {
    }

    public SqliteGameRepository(Func<DbContextOptions<GameScoreDbContext>> optionsFactory)
    {
        _optionsFactory = optionsFactory;
    }

    private GameScoreDbContext CreateContext() => new(_optionsFactory());

    public Task InitializeAsync(CancellationToken ct = default)
    {
        // Offload EF Core first-time model compilation & SQLite native init off the WPF UI thread
        return Task.Run(async () =>
        {
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync(ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "PlayedVersionTitle", "TEXT NOT NULL DEFAULT ''", ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "ImportSource", "TEXT NOT NULL DEFAULT ''", ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "SteamAppId", "TEXT NOT NULL DEFAULT ''", ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "PlaytimeHours", "REAL NULL", ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "AchievementsUnlocked", "INTEGER NULL", ct);
            await EnsureColumnExistsAsync(db, "GameEntries", "AchievementsTotal", "INTEGER NULL", ct);
            await EnsureColumnExistsAsync(db, "GameLists", "IsPinned", "INTEGER NOT NULL DEFAULT 0", ct);

            // Auto-heal any corrupted 0 / out-of-range years from earlier runs
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE GameEntries SET PlayedVersionYear = NULL WHERE PlayedVersionYear IS NOT NULL AND (PlayedVersionYear < 1970 OR PlayedVersionYear > 2035);",
                ct);
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE GameEntries SET OriginalReleaseYear = NULL WHERE OriginalReleaseYear IS NOT NULL AND (OriginalReleaseYear < 1970 OR OriginalReleaseYear > 2035);",
                ct);

            if (!await db.GameLists.AnyAsync(ct))
            {
                db.GameLists.Add(new GameList
                {
                    Name = "主榜",
                    Description = "不含肉鸽、小游戏和联机游戏",
                    SortOrder = 0,
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
            }
        }, ct);
    }

    public async Task<List<GameList>> GetListsAsync(CancellationToken ct = default)
    {
        await using var db = CreateContext();
        return await db.GameLists
            .AsNoTracking()
            .OrderByDescending(l => l.IsPinned)
            .ThenBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);
    }

    public async Task<GameList> AddListAsync(GameList list, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        list.CreatedAt = DateTime.UtcNow;
        db.GameLists.Add(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    public async Task UpdateListAsync(GameList list, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var existing = await db.GameLists.FirstOrDefaultAsync(l => l.Id == list.Id, ct);
        if (existing is null) return;

        existing.Name = list.Name;
        existing.Description = list.Description;
        existing.IsPinned = list.IsPinned;
        existing.SortOrder = list.SortOrder;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteListAsync(int listId, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var existing = await db.GameLists.FirstOrDefaultAsync(l => l.Id == listId, ct);
        if (existing is null) return;

        db.GameLists.Remove(existing);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<GameEntry>> GetGamesByListAsync(int? listId, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        IQueryable<GameEntry> query = db.GameEntries.AsNoTracking();
        if (listId.HasValue)
            query = query.Where(g => g.ListId == listId.Value);

        return await query.ToListAsync(ct);
    }

    public async Task<GameEntry?> GetGameByIdAsync(int id, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        return await db.GameEntries.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);
    }

    public async Task<GameEntry> AddGameAsync(GameEntry entry, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        entry.PlayedVersionYear = SanitizeYear(entry.PlayedVersionYear);
        entry.OriginalReleaseYear = SanitizeYear(entry.OriginalReleaseYear);
        entry.CreatedAt = DateTime.UtcNow;
        entry.UpdatedAt = DateTime.UtcNow;
        entry.List = null;
        db.GameEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task UpdateGameAsync(GameEntry entry, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var existing = await db.GameEntries.FirstOrDefaultAsync(g => g.Id == entry.Id, ct);
        if (existing is null) return;

        existing.ListId = entry.ListId;
        existing.Title = entry.Title;
        existing.EnglishTitle = entry.EnglishTitle;
        existing.PlayedVersionTitle = entry.PlayedVersionTitle;
        existing.PlayedVersionYear = SanitizeYear(entry.PlayedVersionYear);
        existing.Score = entry.Score;
        existing.ScoreLabel = entry.ScoreLabel;
        existing.PlayedPlatforms = entry.PlayedPlatforms;
        existing.OriginalTitle = entry.OriginalTitle;
        existing.OriginalReleaseYear = SanitizeYear(entry.OriginalReleaseYear);
        existing.OriginalPlatforms = entry.OriginalPlatforms;
        existing.Notes = entry.Notes;
        existing.ShortReview = entry.ShortReview;
        existing.LongReview = entry.LongReview;
        existing.CoverUrl = entry.CoverUrl;
        existing.LocalCoverPath = entry.LocalCoverPath;
        existing.ExternalSource = entry.ExternalSource;
        existing.ExternalId = entry.ExternalId;
        existing.ImportSource = entry.ImportSource;
        existing.SteamAppId = entry.SteamAppId;
        existing.PlaytimeHours = entry.PlaytimeHours;
        existing.AchievementsUnlocked = entry.AchievementsUnlocked;
        existing.AchievementsTotal = entry.AchievementsTotal;
        existing.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteGameAsync(int id, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var existing = await db.GameEntries.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (existing is null) return;

        db.GameEntries.Remove(existing);
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> BulkAddGamesAsync(IEnumerable<GameEntry> entries, CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        var list = entries.ToList();
        foreach (var e in list)
        {
            e.PlayedVersionYear = SanitizeYear(e.PlayedVersionYear);
            e.OriginalReleaseYear = SanitizeYear(e.OriginalReleaseYear);
            e.List = null;
            e.CreatedAt = now;
            e.UpdatedAt = now;
        }

        await db.GameEntries.AddRangeAsync(list, ct);
        return await db.SaveChangesAsync(ct);
    }

    private static int? SanitizeYear(int? year)
        => year.HasValue && year.Value >= 1970 && year.Value <= 2035 ? year : null;

    private static async Task EnsureColumnExistsAsync(
        GameScoreDbContext db,
        string tableName,
        string columnName,
        string columnSqlDef,
        CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync(ct);

        await using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = $"PRAGMA table_info({tableName});";
        var exists = false;
        await using (var reader = await checkCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            await using var alterCmd = conn.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnSqlDef};";
            await alterCmd.ExecuteNonQueryAsync(ct);
        }
    }
}
