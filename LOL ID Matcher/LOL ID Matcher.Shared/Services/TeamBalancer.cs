namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Forme d'une partie : nombre de joueurs de chaque équipe (5v5 = 5 et 5, 1v5 = 1 et 5).</summary>
public sealed record GameShape(int SizeA, int SizeB);

/// <summary>Deux joueurs liés : ils jouent dans la même équipe (ou restent ensemble en réserve).</summary>
public sealed record PlayerPair(Guid A, Guid B)
{
    public bool Contains(Guid id) => A == id || B == id;
    public Guid Other(Guid id) => A == id ? B : A;
}

/// <summary>Résultat d'une répartition en parties (deux équipes chacune).</summary>
/// <param name="BrokenLinks">Liens qu'il a fallu ignorer (pas assez de joueurs seuls pour compléter les équipes).</param>
/// <param name="Roles">Rôle attribué à chaque joueur sur le terrain (vide si les rôles ne sont pas demandés).</param>
public sealed record TeamDraw(
    List<(List<Guid> TeamA, List<Guid> TeamB)> Games,
    List<Guid> Reserve,
    List<PlayerPair> BrokenLinks,
    Dictionary<Guid, string> Roles);

/// <summary>Attribution des rôles dans des équipes de 5 (5v5 Aléatoire).</summary>
/// <param name="Roles">Rôles du joueur, du principal au secondaire (codes de <see cref="LOL_ID_Matcher.Shared.Services.Roles"/>).</param>
/// <param name="Weight">
/// Multiplicateur (≥ 1) du coût d'un rôle non principal pour ce joueur : plus il a déjà joué secondaire ou hors rôle,
/// plus on évite de le refaire.
/// </param>
/// <param name="RequireMain">Joueurs qui doivent absolument jouer leur rôle principal.</param>
public sealed record RolePreferences(
    Func<Guid, IReadOnlyList<string>> Roles,
    Func<Guid, int>? Weight = null,
    IReadOnlyCollection<Guid>? RequireMain = null);

/// <summary>Résultat d'une composition Clash : équipes de 5 avec le rôle de chacun.</summary>
public sealed record ClashDraw(
    List<Dictionary<Guid, string>> Teams,
    List<Guid> Reserve,
    List<PlayerPair> BrokenLinks);

/// <summary>Adéquation entre un joueur et le rôle qu'on lui donne.</summary>
public enum RoleFit
{
    Main,
    Secondary,
    /// <summary>Le joueur n'a pas renseigné de rôle.</summary>
    Unknown,
    OffRole,
}

/// <summary>
/// Répartit des joueurs en équipes et réserve. Règles communes, par ordre d'importance :
/// <list type="number">
/// <item>deux joueurs liés restent dans la même équipe (ou ensemble en réserve) ;</item>
/// <item>les joueurs épinglés jouent, puis ceux qui ont le moins joué : personne sur le terrain n'a joué plus
/// qu'un joueur en réserve ;</item>
/// <item>le critère propre au jeu : équipes équilibrées (mini-jeux), ou rôles et niveau (Clash) ;</item>
/// <item>à égalité, le hasard : deux tirages donnent des propositions différentes.</item>
/// </list>
/// Méthode : on manipule des « blocs » (un joueur seul ou une paire liée) et on améliore une répartition
/// de départ par échanges de blocs de même taille, depuis plusieurs départs au hasard.
/// </summary>
public static class TeamBalancer
{
    /// <summary>Écart toléré (points) par rapport à la meilleure répartition trouvée, pour varier les propositions.</summary>
    private const int Tolerance = 100;

    /// <summary>Pénalité d'un joueur sur le terrain qui a plus joué qu'un joueur en réserve : passe avant tout le reste.</summary>
    private const long FairnessPenalty = 1_000_000_000;

    private const int Restarts = 12;

    // ================= Mini-jeux : parties en deux équipes =================

    public static TeamDraw Solve(
        IReadOnlyList<Guid> players,
        IReadOnlyList<GameShape> games,
        Func<Guid, int>? score = null,
        Func<Guid, int>? played = null,
        IReadOnlyCollection<Guid>? forced = null,
        IEnumerable<PlayerPair>? links = null,
        IReadOnlyCollection<Guid>? avoidTeamA = null,
        RolePreferences? roles = null)
    {
        var capacities = games.SelectMany(g => new[] { g.SizeA, g.SizeB }).ToArray();
        var units = BuildUnits(players, capacities, score, played, forced, links, out var broken);

        // Rôles (équipes de 5 seulement) : coût de chaque rôle pour chaque joueur, calculé une fois.
        var rows = roles is null ? null : RoleRows(players, roles);

        // Une partie = deux équipes : son coût est l'écart de points entre elles, plus le coût des rôles.
        var groups = Enumerable.Range(0, games.Count).Select(g => new[] { 2 * g, 2 * g + 1 }).ToArray();
        int Score(Guid id) => score?.Invoke(id) ?? 0;
        long GameCost(int g, List<Guid>[] teams)
        {
            var cost = (long)Math.Abs(teams[2 * g].Sum(Score) - teams[2 * g + 1].Sum(Score));
            if (rows is not null)
                foreach (var team in new[] { teams[2 * g], teams[2 * g + 1] })
                    if (team.Count == ClashTeamSize)
                        cost += BestAssignment(team, rows).Cost;
            return cost;
        }

        var results = Search(units, capacities, groups, GameCost);
        var chosen = Pick(results, r =>
            avoidTeamA is { Count: > 0 } && games.Count == 1 && SameSplit(units, r, avoidTeamA.ToHashSet()));

        var teams = Teams(units, chosen, capacities.Length, out var reserve);
        var draw = Enumerable.Range(0, games.Count).Select(g => (teams[2 * g], teams[2 * g + 1])).ToList();
        var assigned = new Dictionary<Guid, string>();
        if (rows is not null)
            foreach (var team in teams.Where(t => t.Count == ClashTeamSize))
                foreach (var (id, role) in RolesFrom(team, BestAssignment(team, rows).Permutation))
                    assigned[id] = role;
        return new TeamDraw(draw, reserve, broken, assigned);
    }

    /// <summary>Unité de coût d'un rôle en 5v5 (points d'élo) : un rôle secondaire « vaut » 100 points d'écart entre équipes.</summary>
    private const int FiveVsFiveRoleWeight = 100;

    /// <summary>Rôle principal obligatoire non respecté : passe avant l'équilibre, mais après l'équité de la réserve.</summary>
    private const int RequiredMainPenalty = 1_000_000;

    /// <summary>
    /// Rôles d'une équipe de 5 (après un échange manuel, par exemple), avec les mêmes préférences que le tirage.
    /// </summary>
    public static Dictionary<Guid, string> AssignRoles(IReadOnlyList<Guid> team, RolePreferences roles)
    {
        if (team.Count != ClashTeamSize)
            return new Dictionary<Guid, string>();
        var rows = RoleRows(team, roles);
        return RolesFrom(team, BestAssignment(team, rows).Permutation);
    }

    private static Dictionary<Guid, int[]> RoleRows(IEnumerable<Guid> players, RolePreferences prefs) =>
        players.Distinct().ToDictionary(id => id, id =>
        {
            var playerRoles = prefs.Roles(id);
            var weight = Math.Max(1, prefs.Weight?.Invoke(id) ?? 1);
            var required = prefs.RequireMain?.Contains(id) == true && playerRoles.Count > 0;
            return Roles.All.Select(r =>
            {
                var fit = Fit(playerRoles, r.Code);
                if (required && fit != RoleFit.Main)
                    return RequiredMainPenalty;
                return RoleCost(fit) * FiveVsFiveRoleWeight * weight;
            }).ToArray();
        });

    private static Dictionary<Guid, string> RolesFrom(IReadOnlyList<Guid> team, int[] permutation)
    {
        var assignment = new Dictionary<Guid, string>();
        for (var i = 0; i < team.Count && i < ClashTeamSize; i++)
            assignment[team[i]] = Roles.All[permutation[i]].Code;
        return assignment;
    }

    // ================= Clash : équipes de 5 avec un rôle chacun =================

    public const int ClashTeamSize = 5;

    /// <summary>
    /// Poids d'un rôle face à l'écart de niveau (en points d'élo) : le niveau passe d'abord. Pour mettre un joueur à son
    /// rôle principal plutôt que secondaire, on accepte au plus 100 points d'écart en plus (une division) ; 300 pour éviter un hors rôle.
    /// </summary>
    private const int RoleWeight = 100;

    /// <summary>Variété tolérée entre propositions Clash : faible, pour ne jamais sacrifier un rôle principal au hasard.</summary>
    private const int ClashTolerance = 25;

    private static readonly int[][] RolePermutations = Permutations(ClashTeamSize);

    /// <summary>
    /// Compose <paramref name="teamCount"/> équipes de 5 pour Clash. Priorité à l'écart de niveau le plus faible
    /// entre coéquipiers, puis au rôle principal (sinon secondaire, sinon hors rôle). Pas de réserve au sens des
    /// mini-jeux : les joueurs en trop (quand le total n'est pas un multiple de 5) sont ceux qui rendraient les
    /// équipes les moins homogènes. Les joueurs liés restent dans la même équipe.
    /// </summary>
    /// <param name="roles">
    /// Rôles du joueur, du principal au secondaire (codes de <see cref="Roles"/>). Null = pas de rôle (Clash ARAM) :
    /// seul l'écart de niveau compte, et chaque joueur reçoit un rôle vide.
    /// </param>
    public static ClashDraw SolveClash(
        IReadOnlyList<Guid> players,
        int teamCount,
        Func<Guid, int> score,
        Func<Guid, IReadOnlyList<string>>? roles,
        IEnumerable<PlayerPair>? links = null)
    {
        var capacities = Enumerable.Repeat(ClashTeamSize, teamCount).ToArray();
        var units = BuildUnits(players, capacities, score, played: null, forced: null, links, out var broken);
        var groups = Enumerable.Range(0, teamCount).Select(t => new[] { t }).ToArray();

        // Coût de chaque rôle pour chaque joueur, calculé une fois (la recherche l'évalue des milliers de fois).
        var rows = roles is null
            ? null
            : players.ToDictionary(id => id, id => Roles.All.Select(r => RoleCost(Fit(roles(id), r.Code))).ToArray());

        long TeamCost(int t, List<Guid>[] teams)
        {
            var team = teams[t];
            if (team.Count == 0)
                return 0;
            var scores = team.Select(score).ToList();
            long spread = scores.Max() - scores.Min();
            return rows is null ? spread : spread + BestRoleCost(team, rows) * RoleWeight;
        }

        var results = Search(units, capacities, groups, TeamCost);
        var chosen = Pick(results, _ => false, ClashTolerance);
        var teams = Teams(units, chosen, capacities.Length, out var reserve);
        var withRoles = teams
            .Select(team => roles is null ? team.ToDictionary(id => id, _ => "") : BestRoles(team, roles).Assignment)
            .ToList();
        return new ClashDraw(withRoles, reserve, broken);
    }

    /// <summary>Meilleure attribution des 5 rôles aux joueurs d'une équipe, et son coût (0 = tous à leur rôle principal).</summary>
    public static (int Cost, Dictionary<Guid, string> Assignment) BestRoles(IReadOnlyList<Guid> team, Func<Guid, IReadOnlyList<string>> roles)
    {
        var assignment = new Dictionary<Guid, string>();
        if (team.Count == 0)
            return (0, assignment);

        var best = int.MaxValue;
        int[]? bestPermutation = null;
        foreach (var permutation in RolePermutations)
        {
            var cost = 0;
            for (var i = 0; i < team.Count && i < ClashTeamSize; i++)
                cost += RoleCost(Fit(roles(team[i]), Roles.All[permutation[i]].Code));
            if (cost < best)
            {
                best = cost;
                bestPermutation = permutation;
            }
        }
        for (var i = 0; i < team.Count && i < ClashTeamSize; i++)
            assignment[team[i]] = Roles.All[bestPermutation![i]].Code;
        return (best, assignment);
    }

    private static int BestRoleCost(List<Guid> team, Dictionary<Guid, int[]> rows) =>
        team.Count == 0 ? 0 : (int)BestAssignment(team, rows).Cost;

    /// <summary>Meilleure permutation des 5 rôles pour cette équipe selon la table de coûts.</summary>
    private static (long Cost, int[] Permutation) BestAssignment(IReadOnlyList<Guid> team, Dictionary<Guid, int[]> rows)
    {
        var teamRows = team.Select(id => rows[id]).ToArray();
        var best = long.MaxValue;
        var bestPermutation = RolePermutations[0];
        foreach (var permutation in RolePermutations)
        {
            long cost = 0;
            for (var i = 0; i < teamRows.Length && i < ClashTeamSize; i++)
                cost += teamRows[i][permutation[i]];
            if (cost < best)
            {
                best = cost;
                bestPermutation = permutation;
            }
        }
        return (best, bestPermutation);
    }

    /// <summary>Rôle donné par rapport aux rôles du joueur.</summary>
    public static RoleFit Fit(IReadOnlyList<string> playerRoles, string role) =>
        playerRoles.Count == 0 ? RoleFit.Unknown
        : playerRoles[0] == role ? RoleFit.Main
        : playerRoles.Count > 1 && playerRoles[1] == role ? RoleFit.Secondary
        : RoleFit.OffRole;

    private static int RoleCost(RoleFit fit) => fit switch
    {
        RoleFit.Main => 0,
        RoleFit.Secondary => 1,
        RoleFit.Unknown => 1,
        _ => 3,
    };

    private static int[][] Permutations(int n)
    {
        var result = new List<int[]>();
        void Build(List<int> current, bool[] used)
        {
            if (current.Count == n)
            {
                result.Add(current.ToArray());
                return;
            }
            for (var i = 0; i < n; i++)
            {
                if (used[i])
                    continue;
                used[i] = true;
                current.Add(i);
                Build(current, used);
                current.RemoveAt(current.Count - 1);
                used[i] = false;
            }
        }
        Build(new List<int>(), new bool[n]);
        return result.ToArray();
    }

    // ================= Moteur commun =================

    private sealed record Unit(Guid[] Members, int Score, int Priority)
    {
        public int Size => Members.Length;
    }

    /// <summary>Blocs : paires liées et joueurs seuls. Défait des liens si les équipes ne peuvent pas être complétées.</summary>
    private static List<Unit> BuildUnits(
        IReadOnlyList<Guid> players, int[] capacities, Func<Guid, int>? score, Func<Guid, int>? played,
        IReadOnlyCollection<Guid>? forced, IEnumerable<PlayerPair>? links, out List<PlayerPair> broken)
    {
        var present = players.ToHashSet();
        var used = new HashSet<Guid>();
        var pairs = new List<PlayerPair>();
        foreach (var link in links ?? Enumerable.Empty<PlayerPair>())
        {
            if (link.A == link.B || !present.Contains(link.A) || !present.Contains(link.B) || used.Contains(link.A) || used.Contains(link.B))
                continue;
            pairs.Add(link);
            used.Add(link.A);
            used.Add(link.B);
        }

        // Chaque équipe de taille impaire a besoin d'au moins un joueur seul : à défaut, on défait des liens.
        broken = new List<PlayerPair>();
        var singlesNeeded = capacities.Count(c => c % 2 == 1);
        var singles = players.Count - 2 * pairs.Count;
        while (singles < singlesNeeded && pairs.Count > 0)
        {
            broken.Add(pairs[^1]);
            pairs.RemoveAt(pairs.Count - 1);
            singles += 2;
        }

        int Priority(Guid id) => forced?.Contains(id) == true ? -1 : played?.Invoke(id) ?? 0;
        int Score(Guid id) => score?.Invoke(id) ?? 0;

        var units = new List<Unit>();
        var paired = pairs.SelectMany(p => new[] { p.A, p.B }).ToHashSet();
        foreach (var pair in pairs)
            units.Add(new Unit([pair.A, pair.B], Score(pair.A) + Score(pair.B), Math.Min(Priority(pair.A), Priority(pair.B))));
        foreach (var id in players.Where(p => !paired.Contains(p)))
            units.Add(new Unit([id], Score(id), Priority(id)));
        return units;
    }

    /// <summary>
    /// Recherche locale depuis plusieurs départs. Le coût = équité (pénalité forte) + somme des coûts de chaque groupe
    /// d'équipes (une partie pour les mini-jeux, une équipe pour Clash), recalculés seulement là où un échange a eu lieu.
    /// </summary>
    private static List<(int[] Assignment, long Cost)> Search(
        List<Unit> units, int[] capacities, int[][] groups, Func<int, List<Guid>[], long> groupCost)
    {
        var rng = Random.Shared;
        var teamCount = capacities.Length;
        var groupOf = new int[teamCount];
        for (var g = 0; g < groups.Length; g++)
            foreach (var team in groups[g])
                groupOf[team] = g;

        var results = new List<(int[], long)>();
        for (var restart = 0; restart < Restarts; restart++)
        {
            var assignment = InitialPacking(units, capacities, rng);
            var teams = Members(units, assignment, teamCount);
            var costs = Enumerable.Range(0, groups.Length).Select(g => groupCost(g, teams)).ToArray();
            var fairness = Fairness(units, assignment, teamCount);
            var total = costs.Sum() + fairness;

            var iterations = 250 * units.Count;
            for (var it = 0; it < iterations; it++)
            {
                if (!TryMove(units, assignment, teamCount, rng, out var from, out var to, out var undo))
                    continue;

                teams = Members(units, assignment, teamCount);
                var touched = new[] { from, to }.Where(c => c < teamCount).Select(c => groupOf[c]).Distinct().ToArray();
                var previous = touched.Select(g => costs[g]).ToArray();
                foreach (var g in touched)
                    costs[g] = groupCost(g, teams);
                var nextFairness = Fairness(units, assignment, teamCount);
                var next = costs.Sum() + nextFairness;

                if (next <= total)
                {
                    total = next;
                    fairness = nextFairness;
                }
                else
                {
                    undo();
                    for (var k = 0; k < touched.Length; k++)
                        costs[touched[k]] = previous[k];
                }
            }
            results.Add((assignment, total));
        }
        return results;
    }

    /// <summary>Une solution au hasard parmi les meilleures (à la tolérance près), si possible pas une à éviter.</summary>
    private static int[] Pick(List<(int[] Assignment, long Cost)> results, Func<int[], bool> avoid, int tolerance = Tolerance)
    {
        var best = results.Min(r => r.Cost);
        var near = results.Where(r => r.Cost <= best + tolerance).Select(r => r.Assignment).ToList();
        var different = near.Where(a => !avoid(a)).ToList();
        if (different.Count > 0)
            near = different;
        return near[Random.Shared.Next(near.Count)];
    }

    private static List<Guid>[] Members(List<Unit> units, int[] assignment, int teamCount)
    {
        var teams = Enumerable.Range(0, teamCount).Select(_ => new List<Guid>()).ToArray();
        for (var u = 0; u < units.Count; u++)
            if (assignment[u] < teamCount)
                teams[assignment[u]].AddRange(units[u].Members);
        return teams;
    }

    private static List<Guid>[] Teams(List<Unit> units, int[] assignment, int teamCount, out List<Guid> reserve)
    {
        reserve = new List<Guid>();
        for (var u = 0; u < units.Count; u++)
            if (assignment[u] >= teamCount)
                reserve.AddRange(units[u].Members);
        return Members(units, assignment, teamCount);
    }

    /// <summary>
    /// Répartition de départ : les blocs sont pris par ordre de priorité (ex æquo mélangés). Les équipes de taille impaire
    /// reçoivent d'abord un joueur seul, puis tout se remplit par blocs de 2 (une paire, ou deux joueurs seuls) :
    /// ainsi chaque équipe est toujours complétée exactement.
    /// </summary>
    private static int[] InitialPacking(List<Unit> units, int[] capacities, Random rng)
    {
        var reserveIndex = capacities.Length;
        var assignment = Enumerable.Repeat(reserveIndex, units.Count).ToArray();
        var order = Enumerable.Range(0, units.Count).OrderBy(u => units[u].Priority).ThenBy(_ => rng.Next()).ToList();
        var remaining = capacities.ToArray();
        var teamOrder = Enumerable.Range(0, capacities.Length).OrderBy(_ => rng.Next()).ToList();

        // 1) Un joueur seul par équipe de taille impaire.
        foreach (var team in teamOrder.Where(t => remaining[t] % 2 == 1))
        {
            var u = order.FirstOrDefault(x => units[x].Size == 1 && assignment[x] == reserveIndex, -1);
            if (u < 0)
                break;
            assignment[u] = team;
            remaining[team]--;
        }

        // 2) Blocs de 2, par ordre de priorité.
        var blocks = new List<int[]>();
        int? pendingSingle = null;
        foreach (var u in order.Where(x => assignment[x] == reserveIndex))
        {
            if (units[u].Size == 2)
                blocks.Add([u]);
            else if (pendingSingle is { } first)
            {
                blocks.Add([first, u]);
                pendingSingle = null;
            }
            else
                pendingSingle = u;
        }

        var teamIndex = 0;
        foreach (var block in blocks)
        {
            while (teamIndex < teamOrder.Count && remaining[teamOrder[teamIndex]] < 2)
                teamIndex++;
            if (teamIndex >= teamOrder.Count)
                break;
            var team = teamOrder[teamIndex];
            foreach (var u in block)
                assignment[u] = team;
            remaining[team] -= 2;
        }

        // 3) Une place peut rester si les joueurs sont en nombre juste : on la complète avec un joueur seul restant.
        for (var t = 0; t < capacities.Length; t++)
        {
            while (remaining[t] > 0)
            {
                var u = order.FirstOrDefault(x => units[x].Size <= remaining[t] && assignment[x] == reserveIndex, -1);
                if (u < 0)
                    break;
                assignment[u] = t;
                remaining[t] -= units[u].Size;
            }
        }
        return assignment;
    }

    /// <summary>
    /// Échange aléatoire qui préserve la taille des équipes : deux blocs de même taille,
    /// ou une paire contre deux joueurs seuls d'une même autre équipe (ou de la réserve).
    /// </summary>
    private static bool TryMove(List<Unit> units, int[] assignment, int teamCount, Random rng,
        out int from, out int to, out Action undo)
    {
        undo = () => { };
        var u = rng.Next(units.Count);
        var source = assignment[u];
        var target = rng.Next(teamCount + 1); // équipes + réserve
        from = source;
        to = target;
        if (target == source)
            return false;

        var inTarget = Enumerable.Range(0, units.Count).Where(x => assignment[x] == target).ToList();
        if (units[u].Size == 1)
        {
            var candidates = inTarget.Where(x => units[x].Size == 1).ToList();
            if (candidates.Count == 0)
                return false;
            var v = candidates[rng.Next(candidates.Count)];
            assignment[u] = target;
            assignment[v] = source;
            undo = () => { assignment[u] = source; assignment[v] = target; };
            return true;
        }

        var targetPairs = inTarget.Where(x => units[x].Size == 2).ToList();
        var targetSingles = inTarget.Where(x => units[x].Size == 1).ToList();
        var canPair = targetPairs.Count > 0;
        var canSingles = targetSingles.Count >= 2;
        if (!canPair && !canSingles)
            return false;

        if (canPair && (!canSingles || rng.Next(2) == 0))
        {
            var v = targetPairs[rng.Next(targetPairs.Count)];
            assignment[u] = target;
            assignment[v] = source;
            undo = () => { assignment[u] = source; assignment[v] = target; };
        }
        else
        {
            var i = rng.Next(targetSingles.Count);
            var j = (i + 1 + rng.Next(targetSingles.Count - 1)) % targetSingles.Count;
            int v = targetSingles[i], w = targetSingles[j];
            assignment[u] = target;
            assignment[v] = source;
            assignment[w] = source;
            undo = () => { assignment[u] = source; assignment[v] = target; assignment[w] = target; };
        }
        return true;
    }

    /// <summary>Nombre de couples (terrain, réserve) où le joueur sur le terrain a plus joué, × pénalité.</summary>
    private static long Fairness(List<Unit> units, int[] assignment, int teamCount)
    {
        var onField = new List<int>();
        var inReserve = new List<int>();
        for (var u = 0; u < units.Count; u++)
            (assignment[u] < teamCount ? onField : inReserve).Add(units[u].Priority);
        if (inReserve.Count == 0)
            return 0;

        var unfair = 0;
        foreach (var f in onField)
            foreach (var r in inReserve)
                if (f > r)
                    unfair++;
        return unfair * FairnessPenalty;
    }

    private static bool SameSplit(List<Unit> units, int[] assignment, HashSet<Guid> teamA)
    {
        var first = new HashSet<Guid>();
        var second = new HashSet<Guid>();
        for (var u = 0; u < units.Count; u++)
        {
            if (assignment[u] == 0)
                first.UnionWith(units[u].Members);
            else if (assignment[u] == 1)
                second.UnionWith(units[u].Members);
        }
        return first.SetEquals(teamA) || second.SetEquals(teamA);
    }
}
