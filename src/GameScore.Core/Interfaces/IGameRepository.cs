using GameScore.Core.Models;

namespace GameScore.Core.Interfaces;

public interface IGameRepository
{
    Task InitializeAsync(CancellationToken ct = default);

    Task<List<GameList>> GetListsAsync(CancellationToken ct = default);
    Task<GameList> AddListAsync(GameList list, CancellationToken ct = default);
    Task UpdateListAsync(GameList list, CancellationToken ct = default);
    Task DeleteListAsync(int listId, CancellationToken ct = default);

    Task<List<GameEntry>> GetGamesByListAsync(int? listId, CancellationToken ct = default);
    Task<GameEntry?> GetGameByIdAsync(int id, CancellationToken ct = default);
    Task<GameEntry> AddGameAsync(GameEntry entry, CancellationToken ct = default);
    Task UpdateGameAsync(GameEntry entry, CancellationToken ct = default);
    Task DeleteGameAsync(int id, CancellationToken ct = default);
    Task<int> BulkAddGamesAsync(IEnumerable<GameEntry> entries, CancellationToken ct = default);
}
