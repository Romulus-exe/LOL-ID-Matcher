using System.Net;
using System.Net.Http.Json;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>
/// Appels à l'API Riot : vérification des Riot ID (account-v1) et rangs (league-v4).
/// La clé API est conservée dans un fichier local, hors du code source.
/// </summary>
public class RiotAccountService : IRiotAccountService
{
    // account-v1 est global : n'importe quel cluster (europe, americas, asia) trouve tous les comptes.
    private const string AccountUrl = "https://europe.api.riotgames.com/riot/account/v1/accounts/by-riot-id/";

    // league-v4 dépend du serveur de jeu : code OP.GG → hôte de plateforme Riot.
    private static readonly Dictionary<string, string> PlatformHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["euw"] = "euw1", ["eune"] = "eun1", ["na"] = "na1", ["kr"] = "kr", ["jp"] = "jp1",
        ["br"] = "br1", ["lan"] = "la1", ["las"] = "la2", ["oce"] = "oc1", ["tr"] = "tr1",
        ["ru"] = "ru", ["me"] = "me1", ["sg"] = "sg2", ["tw"] = "tw2", ["vn"] = "vn2",
    };

    private readonly RiotRateLimiter _limiter = new();
    private readonly HttpClient _http;
    private readonly string _keyFilePath;
    private string? _apiKey;

    public RiotAccountService(HttpClient http, string keyFilePath)
    {
        _http = http;
        _keyFilePath = keyFilePath;
        if (File.Exists(keyFilePath))
        {
            var key = File.ReadAllText(keyFilePath).Trim();
            _apiKey = key.Length > 0 ? key : null;
        }
    }

    public bool HasApiKey => _apiKey is not null;

    public string? MaskedApiKey => _apiKey is null
        ? null
        : _apiKey.Length <= 10 ? "••••" : $"{_apiKey[..6]}…{_apiKey[^4..]}";

    public Task<RiotAccountLookup> LookupAsync(string gameName, string tagLine, CancellationToken cancellationToken = default)
    {
        if (_apiKey is null)
            return Task.FromResult(new RiotAccountLookup(RiotLookupStatus.NoApiKey));

        return QueryAccountAsync(_apiKey, gameName, tagLine, cancellationToken);
    }

    public async Task<RiotRankLookup> GetSoloRankAsync(string puuid, string region, CancellationToken cancellationToken = default)
    {
        if (_apiKey is null)
            return new RiotRankLookup(RiotLookupStatus.NoApiKey);

        var platform = PlatformHosts.GetValueOrDefault(region, "euw1");
        var url = $"https://{platform}.api.riotgames.com/lol/league/v4/entries/by-puuid/{Uri.EscapeDataString(puuid)}";

        var (status, response) = await SendAsync(_apiKey, url, cancellationToken);
        using (response)
        {
            if (status != RiotLookupStatus.Found)
                return new RiotRankLookup(status);

            var entries = await response!.Content.ReadFromJsonAsync<List<LeagueEntryDto>>(cancellationToken);
            var solo = entries?.FirstOrDefault(e => e.QueueType == "RANKED_SOLO_5x5");
            return solo is null
                ? new RiotRankLookup(RiotLookupStatus.Found) // non classé en SoloQ
                : new RiotRankLookup(RiotLookupStatus.Found, solo.Tier, solo.Rank, solo.LeaguePoints);
        }
    }

    public async Task<RiotKeyCheck> SetApiKeyAsync(string? apiKey)
    {
        apiKey = apiKey?.Trim();
        if (string.IsNullOrEmpty(apiKey))
        {
            if (File.Exists(_keyFilePath))
                File.Delete(_keyFilePath);
            _apiKey = null;
            return RiotKeyCheck.Removed;
        }

        // N'importe quel Riot ID suffit : 200 ou 404 = clé acceptée, 401/403 = clé refusée.
        var probe = await QueryAccountAsync(apiKey, "LolIdMatcher", "0000", CancellationToken.None);
        if (probe.Status == RiotLookupStatus.InvalidApiKey)
            return RiotKeyCheck.Invalid;

        var directory = Path.GetDirectoryName(_keyFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(_keyFilePath, apiKey);
        _apiKey = apiKey;

        return probe.Status is RiotLookupStatus.Found or RiotLookupStatus.NotFound
            ? RiotKeyCheck.Valid
            : RiotKeyCheck.SavedUnverified;
    }

    private async Task<RiotAccountLookup> QueryAccountAsync(string apiKey, string gameName, string tagLine, CancellationToken cancellationToken)
    {
        var url = AccountUrl + Uri.EscapeDataString(gameName.Trim()) + "/" + Uri.EscapeDataString(tagLine.Trim());
        var (status, response) = await SendAsync(apiKey, url, cancellationToken);
        using (response)
        {
            if (status != RiotLookupStatus.Found)
                return new RiotAccountLookup(status);

            var account = await response!.Content.ReadFromJsonAsync<RiotAccountDto>(cancellationToken);
            if (account?.Puuid is null)
                return new RiotAccountLookup(RiotLookupStatus.Error);
            return new RiotAccountLookup(
                RiotLookupStatus.Found,
                account.GameName ?? gameName,
                account.TagLine ?? tagLine,
                account.Puuid);
        }
    }

    /// <summary>Envoie la requête. La réponse n'est renvoyée (à disposer) que pour un 200.</summary>
    private async Task<(RiotLookupStatus Status, HttpResponseMessage? Response)> SendAsync(
        string apiKey, string url, CancellationToken cancellationToken)
    {
        try
        {
            var response = await SendWithLimitAsync(apiKey, url, cancellationToken);
            // Limite atteinte malgré tout (autre appli avec la même clé…) : on attend le délai indiqué et on réessaie une fois.
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10);
                response.Dispose();
                if (retryAfter <= TimeSpan.FromSeconds(130))
                {
                    await Task.Delay(retryAfter, cancellationToken);
                    response = await SendWithLimitAsync(apiKey, url, cancellationToken);
                }
                else
                {
                    return (RiotLookupStatus.RateLimited, null);
                }
            }

            var status = response.StatusCode switch
            {
                HttpStatusCode.OK => RiotLookupStatus.Found,
                HttpStatusCode.NotFound => RiotLookupStatus.NotFound,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => RiotLookupStatus.InvalidApiKey,
                HttpStatusCode.TooManyRequests => RiotLookupStatus.RateLimited,
                _ => RiotLookupStatus.Error,
            };
            if (status == RiotLookupStatus.Found)
                return (status, response);

            response.Dispose();
            return (status, null);
        }
        catch (HttpRequestException)
        {
            return (RiotLookupStatus.Error, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Délai d'attente dépassé.
            return (RiotLookupStatus.Error, null);
        }
    }

    private async Task<HttpResponseMessage> SendWithLimitAsync(string apiKey, string url, CancellationToken cancellationToken)
    {
        await _limiter.WaitAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Riot-Token", apiKey);
        var response = await _http.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("X-App-Rate-Limit", out var values))
            _limiter.UpdateLimits(values.FirstOrDefault());
        return response;
    }

    private sealed record RiotAccountDto(string? Puuid, string? GameName, string? TagLine);

    private sealed record LeagueEntryDto(string? QueueType, string? Tier, string? Rank, int LeaguePoints);
}
