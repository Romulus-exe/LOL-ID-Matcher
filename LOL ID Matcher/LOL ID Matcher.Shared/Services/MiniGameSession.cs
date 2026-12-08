using System.Text.Json;
using System.Text.Json.Serialization;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Une partie : deux équipes (identifiants des joueurs).</summary>
public class TeamSetup
{
    public List<Guid> TeamA { get; set; } = new();
    public List<Guid> TeamB { get; set; } = new();

    /// <summary>
    /// Chaque « Partie jouée » de cette composition : les joueurs comptés à ce moment-là.
    /// La même composition peut jouer plusieurs parties dans la soirée.
    /// </summary>
    public List<List<Guid>> Recordings { get; set; } = new();

    /// <summary>Rôle attribué à chaque joueur dans cette composition (codes de <see cref="LOL_ID_Matcher.Shared.Services.Roles"/>), si le jeu en donne.</summary>
    public Dictionary<Guid, string> Roles { get; set; } = new();

    /// <summary>Pour chaque « Partie jouée » (même ordre que <see cref="Recordings"/>) : rôle principal, secondaire ou hors rôle de chaque joueur.</summary>
    public List<Dictionary<Guid, RoleFit>> RoleRecordings { get; set; } = new();

    /// <summary>Ancien format (une seule partie comptée) : repris dans <see cref="Recordings"/> au chargement.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Guid>? RecordedPlayers { get; set; }

    [JsonIgnore]
    public bool IsRecorded => Recordings.Count > 0;

    [JsonIgnore]
    public int TimesPlayed => Recordings.Count;

    /// <summary>Convertit l'ancien format de sauvegarde.</summary>
    internal void MigrateRecordings()
    {
        if (RecordedPlayers is { Count: > 0 } && Recordings.Count == 0)
            Recordings.Add(RecordedPlayers);
        RecordedPlayers = null;
    }

    [JsonIgnore]
    public IEnumerable<Guid> AllPlayers => TeamA.Concat(TeamB);

    public void Set(IEnumerable<Guid> teamA, IEnumerable<Guid> teamB)
    {
        TeamA = teamA.ToList();
        TeamB = teamB.ToList();
    }
}

/// <summary>Partie de Dodgeball, avec la rotation du joueur seul en 1v5.</summary>
public sealed class DodgeballSetup : TeamSetup
{
    [JsonIgnore]
    public bool IsOneVsFive => TeamA.Count == 1;

    /// <summary>Ordre dans lequel les joueurs passent seuls.</summary>
    public List<Guid> RotationOrder { get; set; } = new();

    /// <summary>Joueurs déjà passés seuls pendant le tour de rotation en cours (le joueur seul actuel compris).</summary>
    public HashSet<Guid> HasBeenSolo { get; set; } = new();

    /// <summary>Numéro du tour de rotation (1 = premier passage de chacun).</summary>
    public int Cycle { get; set; } = 1;

    /// <summary>Remet la rotation en accord avec les joueurs de la partie (après un échange avec une autre partie ou la réserve).</summary>
    public void SyncRotation()
    {
        if (!IsOneVsFive)
        {
            RotationOrder.Clear();
            HasBeenSolo.Clear();
            return;
        }

        var members = AllPlayers.ToHashSet();
        RotationOrder.RemoveAll(id => !members.Contains(id));
        foreach (var id in AllPlayers)
            if (!RotationOrder.Contains(id))
                RotationOrder.Add(id);
        HasBeenSolo.RemoveWhere(id => !members.Contains(id));
        HasBeenSolo.Add(TeamA[0]);
    }
}

/// <summary>Équipe Clash : 5 joueurs (dans <see cref="TeamSetup.TeamA"/>) et le rôle de chacun.</summary>
public sealed class ClashTeamSetup : TeamSetup
{
}

/// <summary>Nombre de parties jouées par un joueur à son rôle principal, à son rôle secondaire et hors rôle.</summary>
public sealed class RoleStats
{
    public int Main { get; set; }
    public int Secondary { get; set; }
    public int OffRole { get; set; }

    /// <summary>« Dette » de rôle : plus elle est haute, plus le joueur doit passer en priorité sur son rôle principal.</summary>
    [JsonIgnore]
    public int Debt => Secondary + 2 * OffRole;

    [JsonIgnore]
    public bool IsEmpty => Main == 0 && Secondary == 0 && OffRole == 0;

    public void Add(RoleFit fit, int delta)
    {
        switch (fit)
        {
            case RoleFit.Main: Main = Math.Max(0, Main + delta); break;
            case RoleFit.Secondary: Secondary = Math.Max(0, Secondary + delta); break;
            case RoleFit.OffRole: OffRole = Math.Max(0, OffRole + delta); break;
        }
    }
}

/// <summary>Parties en cours d'un mini-jeu en équipes, et joueurs en réserve.</summary>
public sealed class MatchSet<T> where T : TeamSetup
{
    public List<T> Games { get; set; } = new();
    public List<Guid> Reserve { get; set; } = new();

    [JsonIgnore]
    public IEnumerable<Guid> AllPlayers => Games.SelectMany(g => g.AllPlayers).Concat(Reserve);
}

/// <summary>
/// Joueurs inscrits à chaque mini-jeu, parties en cours et nombre de parties jouées par joueur.
/// Enregistré dans un fichier JSON local à chaque changement : tout est retrouvé à la réouverture de l'appli.
/// </summary>
public sealed class MiniGameSession
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string? _filePath;
    private readonly object _lock = new();
    private readonly Dictionary<string, List<Guid>> _rosters = new();
    private readonly Dictionary<string, Dictionary<Guid, int>> _played = new();
    private readonly Dictionary<string, HashSet<Guid>> _forced = new();
    private readonly Dictionary<string, HashSet<Guid>> _requiredMain = new();
    private readonly Dictionary<string, Dictionary<Guid, RoleStats>> _roleStats = new();
    private readonly Dictionary<string, List<PlayerPair>> _links = new();
    private readonly Dictionary<string, string> _activeByCategory = new();
    private Bracket? _tournament;

    /// <param name="filePath">Fichier de sauvegarde. Null = rien n'est enregistré (tests).</param>
    public MiniGameSession(string? filePath = null)
    {
        _filePath = filePath;
        Load();
    }

    /// <summary>Jeu affiché sous les cartes de cet onglet (Mini-jeux ou Tournois).</summary>
    public string? ActiveGame(string category) => _activeByCategory.GetValueOrDefault(category);

    public void SetActiveGame(string gameId)
    {
        if (MiniGames.Find(gameId) is not { } game || _activeByCategory.GetValueOrDefault(game.Category) == gameId)
            return;
        _activeByCategory[game.Category] = gameId;
        Save();
    }

    /// <summary>Parties du 5v5 Aléatoire. Après une modification directe, appeler <see cref="Save"/>.</summary>
    public MatchSet<TeamSetup>? RandomFive { get; set; }

    /// <summary>Parties du 5v5. Après une modification directe, appeler <see cref="Save"/>.</summary>
    public MatchSet<TeamSetup>? ClassicFive { get; set; }

    /// <summary>Parties du 5v5 Aléatoire ou du 5v5.</summary>
    public MatchSet<TeamSetup>? GetFive(string gameId) => gameId == MiniGames.ClassicFiveId ? ClassicFive : RandomFive;

    public void SetFive(string gameId, MatchSet<TeamSetup>? set)
    {
        if (gameId == MiniGames.ClassicFiveId)
            ClassicFive = set;
        else
            RandomFive = set;
    }

    /// <summary>Vrai si ce jeu attribue des rôles (le 5v5).</summary>
    public bool UsesRoles(string gameId) => MiniGames.TracksRoles(gameId);

    /// <summary>Équipes Clash. Après une modification directe, appeler <see cref="Save"/>.</summary>
    public MatchSet<ClashTeamSetup>? Clash { get; set; }

    /// <summary>Équipes Clash ARAM. Après une modification directe, appeler <see cref="Save"/>.</summary>
    public MatchSet<ClashTeamSetup>? ClashAram { get; set; }

    /// <summary>Équipes du Clash ou du Clash ARAM.</summary>
    public MatchSet<ClashTeamSetup>? GetClash(string gameId) => gameId == MiniGames.ClashAramId ? ClashAram : Clash;

    public void SetClash(string gameId, MatchSet<ClashTeamSetup>? set)
    {
        if (gameId == MiniGames.ClashAramId)
            ClashAram = set;
        else
            Clash = set;
    }

    /// <summary>Parties du Dodgeball. Après une modification directe, appeler <see cref="Save"/>.</summary>
    public MatchSet<DodgeballSetup>? Dodgeball { get; set; }

    /// <summary>Tableau du tournoi. Un nouveau tableau n'est pas encore compté dans les participations.</summary>
    public Bracket? Tournament
    {
        get => _tournament;
        set
        {
            _tournament = value;
            TournamentRecorded = new List<Guid>();
            Save();
        }
    }

    /// <summary>Joueurs comptés dans les participations pour le tournoi en cours (vide = pas encore compté).</summary>
    public IReadOnlyList<Guid> TournamentRecorded { get; private set; } = new List<Guid>();

    public IReadOnlyList<Guid> Roster(string gameId) =>
        _rosters.TryGetValue(gameId, out var list) ? list : Array.Empty<Guid>();

    /// <summary>Ajoute des joueurs (sans doublon). Renvoie le nombre de joueurs réellement ajoutés.</summary>
    public int Add(string gameId, IEnumerable<Guid> players)
    {
        if (!_rosters.TryGetValue(gameId, out var list))
            _rosters[gameId] = list = new List<Guid>();

        var added = 0;
        foreach (var id in players)
        {
            if (list.Contains(id))
                continue;
            list.Add(id);
            added++;
        }
        if (added > 0)
            ResetGame(gameId);
        return added;
    }

    public void Remove(string gameId, Guid player)
    {
        if (_forced.TryGetValue(gameId, out var forced))
            forced.Remove(player);
        if (_requiredMain.TryGetValue(gameId, out var required))
            required.Remove(player);
        if (_links.TryGetValue(gameId, out var links))
            links.RemoveAll(l => l.Contains(player));
        if (_rosters.TryGetValue(gameId, out var list) && list.Remove(player))
            ResetGame(gameId);
    }

    // ---------- Joueurs liés (même équipe) ----------

    /// <summary>Paires de joueurs liés dans ce jeu : ils jouent dans la même équipe.</summary>
    public IReadOnlyList<PlayerPair> Links(string gameId) =>
        _links.TryGetValue(gameId, out var list) ? list : Array.Empty<PlayerPair>();

    /// <summary>Joueur lié à celui-ci dans ce jeu, s'il y en a un.</summary>
    public Guid? PartnerOf(string gameId, Guid player) =>
        Links(gameId).FirstOrDefault(l => l.Contains(player)) is { } link ? link.Other(player) : null;

    /// <summary>Lie deux joueurs inscrits (chacun ne peut être lié qu'à un seul autre : leurs anciens liens sont retirés).</summary>
    public void LinkPlayers(string gameId, Guid a, Guid b)
    {
        var roster = Roster(gameId);
        if (a == b || !roster.Contains(a) || !roster.Contains(b))
            return;
        if (!_links.TryGetValue(gameId, out var list))
            _links[gameId] = list = new List<PlayerPair>();
        list.RemoveAll(l => l.Contains(a) || l.Contains(b));
        list.Add(new PlayerPair(a, b));
        Save();
    }

    public void Unlink(string gameId, Guid player)
    {
        if (_links.TryGetValue(gameId, out var list) && list.RemoveAll(l => l.Contains(player)) > 0)
            Save();
    }

    /// <summary>
    /// Vrai si les deux joueurs sont dans la même équipe (ou tous deux en réserve) dans les parties en cours ;
    /// null si les équipes ne sont pas tirées.
    /// </summary>
    public bool? AreTogether(string gameId, Guid a, Guid b)
    {
        IEnumerable<List<Guid>>? groups = gameId switch
        {
            MiniGames.RandomFiveId or MiniGames.ClassicFiveId when GetFive(gameId) is { } five =>
                five.Games.SelectMany(g => new[] { g.TeamA, g.TeamB }).Append(five.Reserve),
            MiniGames.DodgeballId when Dodgeball is { } dodge =>
                dodge.Games.SelectMany(g => new[] { g.TeamA, g.TeamB }).Append(dodge.Reserve),
            MiniGames.ClashId or MiniGames.ClashAramId when GetClash(gameId) is { } clash =>
                clash.Games.Select(g => g.TeamA).Append(clash.Reserve),
            _ => null,
        };
        return groups?.Any(group => group.Contains(a) && group.Contains(b));
    }

    // ---------- Rôle principal obligatoire (5v5 Aléatoire) ----------

    /// <summary>Joueurs qui doivent absolument jouer leur rôle principal au prochain tirage.</summary>
    public IReadOnlyCollection<Guid> RequiredMain(string gameId) =>
        _requiredMain.TryGetValue(gameId, out var set) ? set : Array.Empty<Guid>();

    public bool IsMainRequired(string gameId, Guid player) =>
        _requiredMain.TryGetValue(gameId, out var set) && set.Contains(player);

    public void ToggleRequiredMain(string gameId, Guid player)
    {
        if (!Roster(gameId).Contains(player))
            return;
        if (!_requiredMain.TryGetValue(gameId, out var set))
            _requiredMain[gameId] = set = new HashSet<Guid>();
        if (!set.Remove(player))
            set.Add(player);
        Save();
    }

    /// <summary>Parties jouées par ce joueur à son rôle principal, secondaire et hors rôle, pour ce jeu.</summary>
    public RoleStats RoleStatsOf(string gameId, Guid player) =>
        _roleStats.TryGetValue(gameId, out var stats) && stats.TryGetValue(player, out var s) ? s : new RoleStats();

    public bool HasRoleStats(string gameId) =>
        _roleStats.TryGetValue(gameId, out var stats) && stats.Values.Any(s => !s.IsEmpty);

    private void AddRoleStats(string gameId, IReadOnlyDictionary<Guid, RoleFit> fits, int delta)
    {
        if (fits.Count == 0)
            return;
        if (!_roleStats.TryGetValue(gameId, out var stats))
            _roleStats[gameId] = stats = new Dictionary<Guid, RoleStats>();
        foreach (var (id, fit) in fits)
        {
            if (!stats.TryGetValue(id, out var s))
                stats[id] = s = new RoleStats();
            s.Add(fit, delta);
            if (s.IsEmpty)
                stats.Remove(id);
        }
    }

    // ---------- Joueurs épinglés (jouent forcément) ----------

    /// <summary>Joueurs épinglés de ce jeu : ils ne passent jamais en réserve au tirage.</summary>
    public IReadOnlyCollection<Guid> Forced(string gameId) =>
        _forced.TryGetValue(gameId, out var set) ? set : Array.Empty<Guid>();

    public bool IsForced(string gameId, Guid player) =>
        _forced.TryGetValue(gameId, out var set) && set.Contains(player);

    /// <summary>Épingle ou désépingle un joueur inscrit. Pris en compte au prochain tirage (les équipes actuelles ne bougent pas).</summary>
    public void ToggleForced(string gameId, Guid player)
    {
        if (!Roster(gameId).Contains(player))
            return;
        if (!_forced.TryGetValue(gameId, out var set))
            _forced[gameId] = set = new HashSet<Guid>();
        if (!set.Remove(player))
            set.Add(player);
        Save();
    }

    /// <summary>Réinitialise un jeu : plus aucun joueur inscrit, parties ou tableau effacés (les participations restent).</summary>
    public void Clear(string gameId)
    {
        _rosters.Remove(gameId);
        _forced.Remove(gameId);
        _requiredMain.Remove(gameId);
        _links.Remove(gameId);
        ResetGame(gameId);
    }

    /// <summary>Réinitialise tous les jeux d'un onglet (les participations restent).</summary>
    public void ClearCategory(string category)
    {
        foreach (var game in MiniGames.All.Where(g => g.Category == category))
        {
            _rosters.Remove(game.Id);
            _forced.Remove(game.Id);
            _requiredMain.Remove(game.Id);
            _links.Remove(game.Id);
            ResetGame(game.Id, save: false);
        }
        Save();
    }

    /// <summary>
    /// Retire des mini-jeux les joueurs supprimés de la liste. Les participations, elles, ne sont jamais effacées ici
    /// (seulement masquées à l'affichage) : une liste de joueurs vide ou illisible ne doit pas faire perdre l'historique.
    /// </summary>
    public void Prune(IReadOnlySet<Guid> existing)
    {
        var changed = false;
        foreach (var set in _forced.Values.Concat(_requiredMain.Values))
            changed |= set.RemoveWhere(id => !existing.Contains(id)) > 0;
        foreach (var list in _links.Values)
            changed |= list.RemoveAll(l => !existing.Contains(l.A) || !existing.Contains(l.B)) > 0;
        foreach (var (gameId, list) in _rosters)
        {
            if (list.RemoveAll(id => !existing.Contains(id)) > 0)
            {
                ResetGame(gameId, save: false);
                changed = true;
            }
        }
        if (changed)
            Save();
    }

    /// <summary>Efface les parties ou le tableau d'un jeu (appelé aussi quand sa liste de joueurs change).</summary>
    public void ResetGame(string gameId) => ResetGame(gameId, save: true);

    private void ResetGame(string gameId, bool save)
    {
        switch (gameId)
        {
            case MiniGames.RandomFiveId: RandomFive = null; break;
            case MiniGames.ClassicFiveId: ClassicFive = null; break;
            case MiniGames.ClashId: Clash = null; break;
            case MiniGames.ClashAramId: ClashAram = null; break;
            case MiniGames.DodgeballId: Dodgeball = null; break;
            case MiniGames.OugaBougaId:
                _tournament = null;
                TournamentRecorded = new List<Guid>();
                break;
        }
        if (save)
            Save();
    }

    // ---------- Participations ----------

    /// <summary>Nombre de parties jouées par un joueur à ce mini-jeu.</summary>
    public int PlayedCount(string gameId, Guid player) =>
        _played.TryGetValue(gameId, out var counts) && counts.TryGetValue(player, out var n) ? n : 0;

    /// <summary>Parties jouées par joueur à ce mini-jeu (seulement les joueurs qui ont joué).</summary>
    public IReadOnlyDictionary<Guid, int> Played(string gameId) =>
        _played.TryGetValue(gameId, out var counts) ? counts : new Dictionary<Guid, int>();

    /// <summary>Compte une partie de plus pour les joueurs de cette composition (cliquable à chaque partie).</summary>
    /// <param name="fits">Rôle principal, secondaire ou hors rôle de chaque joueur dans cette partie (jeux avec rôles).</param>
    public void RecordMatch(string gameId, TeamSetup match, IReadOnlyDictionary<Guid, RoleFit>? fits = null)
    {
        var players = match.AllPlayers.ToList();
        match.Recordings.Add(players);
        // Liste parallèle à Recordings (complétée si elle date d'avant le suivi des rôles).
        while (match.RoleRecordings.Count < match.Recordings.Count - 1)
            match.RoleRecordings.Add(new Dictionary<Guid, RoleFit>());
        var recordedFits = fits?.ToDictionary(f => f.Key, f => f.Value) ?? new Dictionary<Guid, RoleFit>();
        match.RoleRecordings.Add(recordedFits);
        Increment(gameId, players, +1);
        AddRoleStats(gameId, recordedFits, +1);
        Save();
    }

    /// <summary>Annule la dernière partie comptée pour cette composition (les joueurs comptés à l'époque sont décomptés).</summary>
    public void UnrecordMatch(string gameId, TeamSetup match)
    {
        if (!match.IsRecorded)
            return;
        var last = match.Recordings[^1];
        match.Recordings.RemoveAt(match.Recordings.Count - 1);
        Increment(gameId, last, -1);
        if (match.RoleRecordings.Count > match.Recordings.Count)
        {
            AddRoleStats(gameId, match.RoleRecordings[^1], -1);
            match.RoleRecordings.RemoveAt(match.RoleRecordings.Count - 1);
        }
        Save();
    }

    public void RecordTournament()
    {
        if (_tournament is null || TournamentRecorded.Count > 0)
            return;
        TournamentRecorded = _tournament.Players.ToList();
        Increment(MiniGames.OugaBougaId, TournamentRecorded, +1);
        Save();
    }

    public void UnrecordTournament()
    {
        if (TournamentRecorded.Count == 0)
            return;
        Increment(MiniGames.OugaBougaId, TournamentRecorded, -1);
        TournamentRecorded = new List<Guid>();
        Save();
    }

    /// <summary>Remet à zéro les participations d'un mini-jeu.</summary>
    public void ResetPlayed(string gameId)
    {
        _played.Remove(gameId);
        _roleStats.Remove(gameId);
        // Les parties en cours ne sont plus comptées : on peut les valider à nouveau.
        foreach (var match in Matches(gameId))
        {
            match.Recordings.Clear();
            match.RoleRecordings.Clear();
        }
        if (gameId == MiniGames.OugaBougaId)
            TournamentRecorded = new List<Guid>();
        Save();
    }

    private IEnumerable<TeamSetup> Matches(string gameId) => gameId switch
    {
        MiniGames.RandomFiveId or MiniGames.ClassicFiveId => GetFive(gameId)?.Games ?? Enumerable.Empty<TeamSetup>(),
        MiniGames.ClashId or MiniGames.ClashAramId => GetClash(gameId)?.Games.Cast<TeamSetup>() ?? Enumerable.Empty<TeamSetup>(),
        MiniGames.DodgeballId => Dodgeball?.Games.Cast<TeamSetup>() ?? Enumerable.Empty<TeamSetup>(),
        _ => Enumerable.Empty<TeamSetup>(),
    };

    private void Increment(string gameId, IEnumerable<Guid> players, int delta)
    {
        if (!_played.TryGetValue(gameId, out var counts))
            _played[gameId] = counts = new Dictionary<Guid, int>();
        foreach (var id in players)
        {
            var n = counts.GetValueOrDefault(id) + delta;
            if (n > 0)
                counts[id] = n;
            else
                counts.Remove(id);
        }
    }

    // ---------- Sauvegarde ----------

    /// <summary>Enregistre l'état. À appeler après toute modification faite directement sur les parties ou le tableau.</summary>
    public void Save()
    {
        if (_filePath is null)
            return;

        var state = new SavedState
        {
            ActiveByCategory = new Dictionary<string, string>(_activeByCategory),
            Rosters = _rosters.ToDictionary(r => r.Key, r => r.Value.ToList()),
            RandomFive = RandomFive,
            ClassicFive = ClassicFive,
            Dodgeball = Dodgeball,
            Clash = Clash,
            ClashAram = ClashAram,
            Tournament = _tournament?.ToSnapshot(),
            TournamentRecorded = TournamentRecorded.ToList(),
            Played = _played.ToDictionary(p => p.Key, p => new Dictionary<Guid, int>(p.Value)),
            Forced = _forced.Where(f => f.Value.Count > 0).ToDictionary(f => f.Key, f => f.Value.ToList()),
            RequiredMain = _requiredMain.Where(f => f.Value.Count > 0).ToDictionary(f => f.Key, f => f.Value.ToList()),
            RoleStats = _roleStats.Where(s => s.Value.Count > 0).ToDictionary(s => s.Key, s => new Dictionary<Guid, RoleStats>(s.Value)),
            Links = _links.Where(l => l.Value.Count > 0).ToDictionary(l => l.Key, l => l.Value.ToList()),
        };

        lock (_lock)
        {
            try
            {
                var directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                // Fichier temporaire puis remplacement, pour ne jamais laisser un fichier à moitié écrit.
                var tempPath = _filePath + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(state, JsonOptions));
                File.Move(tempPath, _filePath, overwrite: true);
            }
            catch (IOException)
            {
                // Disque indisponible : on garde l'état en mémoire, la prochaine sauvegarde réessaiera.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void Load()
    {
        if (_filePath is null || !File.Exists(_filePath))
            return;

        SavedState? state;
        try
        {
            state = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(_filePath), JsonOptions);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return; // Fichier illisible (ou d'un ancien format) : on repart de zéro.
        }
        if (state is null)
            return;

        foreach (var gameId in (state.ActiveByCategory?.Values ?? Enumerable.Empty<string>()).Append(state.ActiveGameId))
            if (MiniGames.Find(gameId) is { } game && !_activeByCategory.ContainsKey(game.Category))
                _activeByCategory[game.Category] = game.Id;
        foreach (var (gameId, list) in state.Rosters ?? new())
            if (MiniGames.Find(gameId) is not null && list is not null)
                _rosters[gameId] = list.Distinct().ToList();

        foreach (var (gameId, counts) in state.Played ?? new())
            if (MiniGames.Find(gameId) is not null && counts is not null)
                _played[gameId] = counts.Where(c => c.Value > 0).ToDictionary(c => c.Key, c => c.Value);

        foreach (var (gameId, list) in state.Links ?? new())
        {
            if (list is null || !_rosters.TryGetValue(gameId, out var roster))
                continue;
            var kept = new List<PlayerPair>();
            foreach (var pair in list.Where(l => l is not null && l.A != l.B && roster.Contains(l.A) && roster.Contains(l.B)))
                if (!kept.Any(k => k.Contains(pair.A) || k.Contains(pair.B)))
                    kept.Add(pair);
            _links[gameId] = kept;
        }

        foreach (var (gameId, list) in state.Forced ?? new())
            if (list is not null && _rosters.TryGetValue(gameId, out var roster))
                _forced[gameId] = list.Where(roster.Contains).ToHashSet();

        foreach (var (gameId, list) in state.RequiredMain ?? new())
            if (list is not null && _rosters.TryGetValue(gameId, out var roster))
                _requiredMain[gameId] = list.Where(roster.Contains).ToHashSet();

        foreach (var (gameId, stats) in state.RoleStats ?? new())
            if (MiniGames.Find(gameId) is not null && stats is not null)
                _roleStats[gameId] = stats.Where(s => s.Value is { IsEmpty: false }).ToDictionary(s => s.Key, s => s.Value);

        // Les parties ne sont reprises que si elles correspondent exactement aux joueurs inscrits.
        foreach (var game in (state.RandomFive?.Games ?? new()).Concat(state.ClassicFive?.Games ?? new()).Concat<TeamSetup>(state.Dodgeball?.Games ?? new()))
            game.MigrateRecordings();

        if (state.RandomFive is { } five && five.Games.Count > 0 && SameSet(five.AllPlayers, Roster(MiniGames.RandomFiveId)))
            RandomFive = five;
        if (state.ClassicFive is { } classic && classic.Games.Count > 0 && SameSet(classic.AllPlayers, Roster(MiniGames.ClassicFiveId)))
            ClassicFive = classic;

        if (state.Clash is { } clash && clash.Games.Count > 0 && SameSet(clash.AllPlayers, Roster(MiniGames.ClashId)))
            Clash = clash;
        if (state.ClashAram is { } aram && aram.Games.Count > 0 && SameSet(aram.AllPlayers, Roster(MiniGames.ClashAramId)))
            ClashAram = aram;

        if (state.Dodgeball is { } dodge && dodge.Games.Count > 0 && SameSet(dodge.AllPlayers, Roster(MiniGames.DodgeballId)))
        {
            foreach (var game in dodge.Games)
                game.SyncRotation();
            Dodgeball = dodge;
        }

        if (Bracket.FromSnapshot(state.Tournament) is { } bracket && SameSet(bracket.Players, Roster(MiniGames.OugaBougaId)))
        {
            _tournament = bracket;
            TournamentRecorded = state.TournamentRecorded ?? new List<Guid>();
        }
    }

    private static bool SameSet(IEnumerable<Guid> a, IReadOnlyList<Guid> b)
    {
        var list = a.ToList();
        return list.Count == b.Count && list.ToHashSet().SetEquals(b);
    }

    private sealed class SavedState
    {
        /// <summary>Ancien format (un seul jeu ouvert) : repris au chargement.</summary>
        public string? ActiveGameId { get; set; }
        public Dictionary<string, string>? ActiveByCategory { get; set; }
        public Dictionary<string, List<Guid>>? Rosters { get; set; }
        public MatchSet<TeamSetup>? RandomFive { get; set; }
        public MatchSet<TeamSetup>? ClassicFive { get; set; }
        public MatchSet<ClashTeamSetup>? Clash { get; set; }
        public MatchSet<ClashTeamSetup>? ClashAram { get; set; }
        public MatchSet<DodgeballSetup>? Dodgeball { get; set; }
        public List<List<BracketMatchSnapshot>>? Tournament { get; set; }
        public List<Guid>? TournamentRecorded { get; set; }
        public Dictionary<string, Dictionary<Guid, int>>? Played { get; set; }
        public Dictionary<string, List<Guid>>? Forced { get; set; }
        public Dictionary<string, List<Guid>>? RequiredMain { get; set; }
        public Dictionary<string, Dictionary<Guid, RoleStats>>? RoleStats { get; set; }
        public Dictionary<string, List<PlayerPair>>? Links { get; set; }
    }
}
