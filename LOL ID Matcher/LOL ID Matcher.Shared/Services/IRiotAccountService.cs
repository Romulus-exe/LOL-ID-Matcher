namespace LOL_ID_Matcher.Shared.Services;

public enum RiotLookupStatus
{
    Found,
    NotFound,
    NoApiKey,
    InvalidApiKey,
    RateLimited,
    Error,
}

public record RiotAccountLookup(
    RiotLookupStatus Status,
    string? GameName = null,
    string? TagLine = null,
    string? Puuid = null);

public enum RiotKeyCheck
{
    Valid,
    Invalid,
    /// <summary>L'API Riot n'a pas pu être jointe : la clé est enregistrée sans être vérifiée.</summary>
    SavedUnverified,
    Removed,
}

public interface IRiotAccountService
{
    bool HasApiKey { get; }

    /// <summary>Clé masquée pour l'affichage (ex. « RGAPI-…1a2b »). Jamais la clé complète.</summary>
    string? MaskedApiKey { get; }

    /// <summary>Cherche un compte Riot par Riot ID (pseudo + tag).</summary>
    Task<RiotAccountLookup> LookupAsync(string gameName, string tagLine, CancellationToken cancellationToken = default);

    /// <summary>Vérifie puis enregistre la clé API. Une clé vide la supprime.</summary>
    Task<RiotKeyCheck> SetApiKeyAsync(string? apiKey);
}
