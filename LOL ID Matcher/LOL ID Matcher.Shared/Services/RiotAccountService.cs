using System.Net;
using System.Net.Http.Json;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>
/// Vérifie l'existence d'un Riot ID via l'API Riot (account-v1).
/// La clé API est conservée dans un fichier local, hors du code source.
/// </summary>
public class RiotAccountService : IRiotAccountService
{
    // account-v1 est global : n'importe quel cluster (europe, americas, asia) trouve tous les comptes.
    private const string BaseUrl = "https://europe.api.riotgames.com/riot/account/v1/accounts/by-riot-id/";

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

        return QueryAsync(_apiKey, gameName, tagLine, cancellationToken);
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
        var probe = await QueryAsync(apiKey, "LolIdMatcher", "0000", CancellationToken.None);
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

    private async Task<RiotAccountLookup> QueryAsync(string apiKey, string gameName, string tagLine, CancellationToken cancellationToken)
    {
        var url = BaseUrl + Uri.EscapeDataString(gameName.Trim()) + "/" + Uri.EscapeDataString(tagLine.Trim());
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Riot-Token", apiKey);

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    var account = await response.Content.ReadFromJsonAsync<RiotAccountDto>(cancellationToken);
                    if (account?.Puuid is null)
                        return new RiotAccountLookup(RiotLookupStatus.Error);
                    return new RiotAccountLookup(
                        RiotLookupStatus.Found,
                        account.GameName ?? gameName,
                        account.TagLine ?? tagLine,
                        account.Puuid);
                case HttpStatusCode.NotFound:
                    return new RiotAccountLookup(RiotLookupStatus.NotFound);
                case HttpStatusCode.Unauthorized:
                case HttpStatusCode.Forbidden:
                    return new RiotAccountLookup(RiotLookupStatus.InvalidApiKey);
                case HttpStatusCode.TooManyRequests:
                    return new RiotAccountLookup(RiotLookupStatus.RateLimited);
                default:
                    return new RiotAccountLookup(RiotLookupStatus.Error);
            }
        }
        catch (HttpRequestException)
        {
            return new RiotAccountLookup(RiotLookupStatus.Error);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Délai d'attente dépassé.
            return new RiotAccountLookup(RiotLookupStatus.Error);
        }
    }

    private sealed record RiotAccountDto(string? Puuid, string? GameName, string? TagLine);
}
