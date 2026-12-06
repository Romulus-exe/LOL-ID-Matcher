namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Forme d'une partie : nombre de joueurs de chaque équipe (5v5 = 5 et 5, 1v5 = 1 et 5).</summary>
public sealed record GameShape(int SizeA, int SizeB);

/// <summary>Deux joueurs liés : ils jouent dans la même équipe (ou restent ensemble en réserve).</summary>
public sealed record PlayerPair(Guid A, Guid B)
{
    public bool Contains(Guid id) => A == id || B == id;
    public Guid Other(Guid id) => A == id ? B : A;
}

/// <summary>Résultat d'une répartition.</summary>
/// <param name="BrokenLinks">Liens qu'il a fallu ignorer (pas assez de joueurs seuls pour compléter les équipes).</param>
public sealed record TeamDraw(
    List<(List<Guid> TeamA, List<Guid> TeamB)> Games,
    List<Guid> Reserve,
    List<PlayerPair> BrokenLinks);

/// <summary>
/// Répartit des joueurs en parties (deux équipes chacune) et réserve. Les règles, par ordre d'importance :
/// <list type="number">
/// <item>deux joueurs liés restent dans la même équipe (ou ensemble en réserve) ;</item>
/// <item>les joueurs épinglés jouent, puis ceux qui ont le moins joué : personne sur le terrain n'a joué plus
/// qu'un joueur en réserve ;</item>
/// <item>les équipes de chaque partie sont les plus équilibrées possible (si des points sont fournis) ;</item>
/// <item>à égalité, le hasard : deux tirages donnent des propositions différentes.</item>
/// </list>
/// Méthode : on manipule des « blocs » (un joueur seul ou une paire liée) et on améliore une répartition
/// de départ par échanges de blocs de même taille, depuis plusieurs départs au hasard.
/// </summary>
public static class TeamBalancer
{
    /// <summary>Écart toléré (points cumulés) par rapport à la meilleure répartition trouvée, pour varier les propositions.</summary>
    private const int Tolerance = 100;

    /// <summary>Pénalité d'un joueur sur le terrain qui a plus joué qu'un joueur en réserve : passe avant tout équilibre.</summary>
    private const long FairnessPenalty = 1_000_000;

    private const int Restarts = 12;

    public static TeamDraw Solve(
        IReadOnlyList<Guid> players,
        IReadOnlyList<GameShape> games,
        Func<Guid, int>? score = null,
        Func<Guid, int>? played = null,
        IReadOnlyCollection<Guid>? forced = null,
        IEnumerable<PlayerPair>? links = null,
        IReadOnlyCollection<Guid>? avoidTeamA = null)
    {
        var rng = Random.Shared;
        var teamCount = games.Count * 2;
        var capacities = games.SelectMany(g => new[] { g.SizeA, g.SizeB }).ToArray();

        // ---------- Blocs ----------
        var present = players.ToHashSet();
        var pairs = (links ?? Enumerable.Empty<PlayerPair>())
            .Where(l => l.A != l.B && present.Contains(l.A) && present.Contains(l.B))
            .ToList();
        var inPair = new HashSet<Guid>();
        var validPairs = new List<PlayerPair>();
        foreach (var pair in pairs)
            if (!inPair.Contains(pair.A) && !inPair.Contains(pair.B))
            {
                validPairs.Add(pair);
                inPair.Add(pair.A);
                inPair.Add(pair.B);
            }

        // Chaque équipe de taille impaire a besoin d'au moins un joueur seul : à défaut, on défait des liens.
        var broken = new List<PlayerPair>();
        var singlesNeeded = capacities.Count(c => c % 2 == 1);
        var singles = players.Count(p => !inPair.Contains(p));
        while (singles < singlesNeeded && validPairs.Count > 0)
        {
            var pair = validPairs[^1];
            validPairs.RemoveAt(validPairs.Count - 1);
            broken.Add(pair);
            singles += 2;
        }

        int Priority(Guid id) => forced?.Contains(id) == true ? -1 : played?.Invoke(id) ?? 0;
        int Score(Guid id) => score?.Invoke(id) ?? 0;

        var units = new List<Unit>();
        var paired = validPairs.SelectMany(p => new[] { p.A, p.B }).ToHashSet();
        foreach (var pair in validPairs)
            units.Add(new Unit([pair.A, pair.B], Score(pair.A) + Score(pair.B), Math.Min(Priority(pair.A), Priority(pair.B))));
        foreach (var id in players.Where(p => !paired.Contains(p)))
            units.Add(new Unit([id], Score(id), Priority(id)));

        // ---------- Recherche ----------
        var results = new List<(int[] Assignment, long Cost)>();
        for (var restart = 0; restart < Restarts; restart++)
        {
            var assignment = InitialPacking(units, capacities, rng);
            var cost = Cost(units, assignment, teamCount);
            var iterations = 250 * units.Count;
            for (var it = 0; it < iterations; it++)
            {
                if (!TryMove(units, assignment, teamCount, rng, out var undo))
                    continue;
                var next = Cost(units, assignment, teamCount);
                if (next <= cost)
                    cost = next;
                else
                    undo();
            }
            results.Add((assignment, cost));
        }

        // Une solution parmi les meilleures, si possible différente de l'équipe actuelle.
        var best = results.Min(r => r.Cost);
        var near = results.Where(r => r.Cost <= best + Tolerance).ToList();
        if (avoidTeamA is { Count: > 0 } && games.Count == 1)
        {
            var avoid = avoidTeamA.ToHashSet();
            var different = near.Where(r => !SameSplit(units, r.Assignment, avoid)).ToList();
            if (different.Count > 0)
                near = different;
        }
        var chosen = near[rng.Next(near.Count)].Assignment;

        // ---------- Résultat ----------
        var teams = Enumerable.Range(0, teamCount).Select(_ => new List<Guid>()).ToArray();
        var reserve = new List<Guid>();
        for (var u = 0; u < units.Count; u++)
            (chosen[u] < teamCount ? teams[chosen[u]] : reserve).AddRange(units[u].Members);

        var draw = Enumerable.Range(0, games.Count).Select(g => (teams[2 * g], teams[2 * g + 1])).ToList();
        return new TeamDraw(draw, reserve, broken);
    }

    private sealed record Unit(Guid[] Members, int Score, int Priority)
    {
        public int Size => Members.Length;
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
    private static bool TryMove(List<Unit> units, int[] assignment, int teamCount, Random rng, out Action undo)
    {
        undo = () => { };
        var u = rng.Next(units.Count);
        var from = assignment[u];
        var to = rng.Next(teamCount + 1); // équipes + réserve
        if (to == from)
            return false;

        var inTarget = Enumerable.Range(0, units.Count).Where(x => assignment[x] == to).ToList();
        if (units[u].Size == 1)
        {
            var candidates = inTarget.Where(x => units[x].Size == 1).ToList();
            if (candidates.Count == 0)
                return false;
            var v = candidates[rng.Next(candidates.Count)];
            assignment[u] = to;
            assignment[v] = from;
            undo = () => { assignment[u] = from; assignment[v] = to; };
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
            assignment[u] = to;
            assignment[v] = from;
            undo = () => { assignment[u] = from; assignment[v] = to; };
        }
        else
        {
            var i = rng.Next(targetSingles.Count);
            var j = (i + 1 + rng.Next(targetSingles.Count - 1)) % targetSingles.Count;
            int v = targetSingles[i], w = targetSingles[j];
            assignment[u] = to;
            assignment[v] = from;
            assignment[w] = from;
            undo = () => { assignment[u] = from; assignment[v] = to; assignment[w] = to; };
        }
        return true;
    }

    /// <summary>Équité (pénalité forte) + somme des écarts de points entre les deux équipes de chaque partie.</summary>
    private static long Cost(List<Unit> units, int[] assignment, int teamCount)
    {
        var sums = new long[teamCount];
        var maxOnFieldPriority = new List<int>();
        var reservePriorities = new List<int>();
        for (var u = 0; u < units.Count; u++)
        {
            if (assignment[u] < teamCount)
            {
                sums[assignment[u]] += units[u].Score;
                maxOnFieldPriority.Add(units[u].Priority);
            }
            else
            {
                reservePriorities.Add(units[u].Priority);
            }
        }

        long cost = 0;
        for (var g = 0; g < teamCount / 2; g++)
            cost += Math.Abs(sums[2 * g] - sums[2 * g + 1]);

        if (reservePriorities.Count > 0)
        {
            var unfair = 0;
            foreach (var onField in maxOnFieldPriority)
                foreach (var inReserve in reservePriorities)
                    if (onField > inReserve)
                        unfair++;
            cost += unfair * FairnessPenalty;
        }
        return cost;
    }

    private static bool SameSplit(List<Unit> units, int[] assignment, HashSet<Guid> teamA)
    {
        var first = new HashSet<Guid>();
        for (var u = 0; u < units.Count; u++)
            if (assignment[u] == 0)
                first.UnionWith(units[u].Members);
        if (first.SetEquals(teamA))
            return true;
        var second = new HashSet<Guid>();
        for (var u = 0; u < units.Count; u++)
            if (assignment[u] == 1)
                second.UnionWith(units[u].Members);
        return second.SetEquals(teamA);
    }
}
