using GameScore.Core.Models;

namespace GameScore.Core.Interfaces;

public interface IGameMetadataProvider
{
    string ProviderName { get; }
    bool RequiresCredentials { get; }
    bool IsConfigured { get; }

    Task<IReadOnlyList<ExternalGameSearchResult>> SearchAsync(string query, int limit = 20, CancellationToken ct = default);
    Task<ExternalGameSearchResult?> GetDetailsAsync(string externalId, CancellationToken ct = default);
}
