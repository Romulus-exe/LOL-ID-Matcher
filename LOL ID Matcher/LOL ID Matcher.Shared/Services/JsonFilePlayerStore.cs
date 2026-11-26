using System.Text.Json;
using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Stocke les joueurs dans un fichier JSON local.</summary>
public class JsonFilePlayerStore : IPlayerStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<PlayerLink>? _cache;

    public JsonFilePlayerStore(string filePath)
    {
        _filePath = filePath;
    }

    public async Task<List<PlayerLink>> GetAllAsync()
    {
        await _lock.WaitAsync();
        try
        {
            var players = await LoadAsync();
            return players.Select(Clone).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task AddAsync(PlayerLink player) => MutateAsync(list => list.Add(Clone(player)));

    public Task UpdateAsync(PlayerLink player) => MutateAsync(list =>
    {
        var index = list.FindIndex(p => p.Id == player.Id);
        if (index >= 0)
            list[index] = Clone(player);
    });

    public Task UpdateManyAsync(IEnumerable<PlayerLink> players) => MutateAsync(list =>
    {
        foreach (var player in players)
        {
            var index = list.FindIndex(p => p.Id == player.Id);
            if (index >= 0)
                list[index] = Clone(player);
        }
    });

    public Task DeleteAsync(Guid id) => MutateAsync(list => list.RemoveAll(p => p.Id == id));

    private async Task MutateAsync(Action<List<PlayerLink>> change)
    {
        await _lock.WaitAsync();
        try
        {
            var players = await LoadAsync();
            change(players);
            await SaveAsync(players);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<PlayerLink>> LoadAsync()
    {
        if (_cache is not null)
            return _cache;

        if (!File.Exists(_filePath))
            return _cache = new List<PlayerLink>();

        await using var stream = File.OpenRead(_filePath);
        _cache = await JsonSerializer.DeserializeAsync<List<PlayerLink>>(stream, JsonOptions) ?? new List<PlayerLink>();
        return _cache;
    }

    private async Task SaveAsync(List<PlayerLink> players)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // Écriture dans un fichier temporaire puis remplacement, pour ne jamais corrompre les données.
        var tempPath = _filePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, players, JsonOptions);
        }
        File.Move(tempPath, _filePath, overwrite: true);
        _cache = players;
    }

    // Copie complète (tous les champs, y compris ceux ajoutés plus tard).
    private static PlayerLink Clone(PlayerLink p) =>
        JsonSerializer.Deserialize<PlayerLink>(JsonSerializer.Serialize(p))!;
}
