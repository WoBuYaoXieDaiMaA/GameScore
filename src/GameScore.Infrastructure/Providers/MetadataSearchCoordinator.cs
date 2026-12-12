using GameScore.Core.Interfaces;

namespace GameScore.Infrastructure.Providers;

public class MetadataSearchCoordinator
{
    private readonly IReadOnlyList<IGameMetadataProvider> _providers;

    public MetadataSearchCoordinator(IEnumerable<IGameMetadataProvider> providers)
    {
        _providers = providers.ToList();
    }

    public IReadOnlyList<IGameMetadataProvider> Providers => _providers;

    public IGameMetadataProvider ResolveProvider(string? preferredName = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredName) &&
            !string.Equals(preferredName, "Auto", StringComparison.OrdinalIgnoreCase))
        {
            var exact = _providers.FirstOrDefault(p =>
                string.Equals(p.ProviderName, preferredName, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact;
        }

        // Auto priority: IGDB (if configured) -> RAWG (if configured) -> Bangumi (zero-key all-platform Chinese) -> Steam
        return _providers.FirstOrDefault(p => p.ProviderName == "IGDB" && p.IsConfigured)
            ?? _providers.FirstOrDefault(p => p.ProviderName == "RAWG" && p.IsConfigured)
            ?? _providers.FirstOrDefault(p => p.ProviderName == "Bangumi" && p.IsConfigured)
            ?? _providers.FirstOrDefault(p => p.IsConfigured)
            ?? _providers[0];
    }
}
