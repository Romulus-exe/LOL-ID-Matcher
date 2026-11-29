using System.Numerics;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Répartit des joueurs en deux équipes, au hasard ou en équilibrant leurs points.</summary>
public static class TeamBalancer
{
    /// <summary>Écart toléré (en points cumulés) par rapport à la meilleure répartition pour proposer de la variété.</summary>
    private const int Tolerance = 100;

    /// <summary>Au-delà, la recherche exhaustive devient trop longue : on passe à une répartition gloutonne.</summary>
    private const int MaxExhaustivePlayers = 20;

    /// <summary>Tirage au sort : la première équipe reçoit <paramref name="sizeA"/> joueurs.</summary>
    public static (List<Guid> TeamA, List<Guid> TeamB) Random(IReadOnlyList<Guid> players, int sizeA)
    {
        var shuffled = players.ToArray();
        System.Random.Shared.Shuffle(shuffled);
        return (shuffled.Take(sizeA).ToList(), shuffled.Skip(sizeA).ToList());
    }

    /// <summary>
    /// Propose deux équipes de même taille dont les points cumulés sont les plus proches possible.
    /// Le choix est tiré au hasard parmi les répartitions quasi optimales, en évitant <paramref name="current"/>
    /// pour qu'un nouvel appel donne une autre proposition.
    /// </summary>
    public static (List<Guid> TeamA, List<Guid> TeamB) Balance(
        IReadOnlyList<Guid> players, Func<Guid, int> score, IReadOnlyCollection<Guid>? current = null)
    {
        var n = players.Count;
        if (n < 2)
            return (players.ToList(), new List<Guid>());
        if (n > MaxExhaustivePlayers)
            return Greedy(players, score);

        var half = n / 2;
        var scores = players.Select(score).ToArray();
        var total = scores.Sum();

        // Le joueur 0 est toujours dans l'équipe A : chaque répartition n'est comptée qu'une fois.
        var candidates = new List<(int Mask, int Diff)>();
        for (var mask = 1; mask < 1 << n; mask += 2)
        {
            if (BitOperations.PopCount((uint)mask) != half)
                continue;
            var sumA = 0;
            for (var i = 0; i < n; i++)
                if ((mask & (1 << i)) != 0)
                    sumA += scores[i];
            candidates.Add((mask, Math.Abs(total - 2 * sumA)));
        }

        var currentMask = current is null ? (int?)null : NormalizedMask(players, current);
        var pool = candidates.Where(c => c.Mask != currentMask).ToList();
        if (pool.Count == 0)
            pool = candidates;

        var best = pool.Min(c => c.Diff);
        var near = pool.Where(c => c.Diff <= best + Tolerance).ToList();
        var chosen = near[System.Random.Shared.Next(near.Count)].Mask;

        var teamA = new List<Guid>();
        var teamB = new List<Guid>();
        for (var i = 0; i < n; i++)
            ((chosen & (1 << i)) != 0 ? teamA : teamB).Add(players[i]);

        // Côté bleu / rouge au hasard.
        return System.Random.Shared.Next(2) == 0 ? (teamA, teamB) : (teamB, teamA);
    }

    /// <summary>
    /// Forme <paramref name="games"/> parties de <paramref name="gameSize"/> joueurs, chacune coupée en deux équipes
    /// équilibrées ; les joueurs restants vont en réserve. Avec une seule partie, on teste toutes les façons de choisir
    /// les joueurs qui jouent et on garde la plus équilibrée ; avec plusieurs, on cherche par échanges successifs
    /// la répartition qui équilibre le mieux chaque partie.
    /// </summary>
    /// <param name="played">Parties déjà jouées par joueur : ceux qui ont le moins joué passent en priorité (voir <see cref="SplitByPriority"/>).</param>
    /// <param name="forced">Joueurs épinglés : ils jouent quoi qu'il arrive.</param>
    /// <param name="current">Première équipe actuelle (une seule partie, sans réserve) : évitée pour proposer autre chose.</param>
    public static (List<(List<Guid> TeamA, List<Guid> TeamB)> Games, List<Guid> Reserve) BalanceGames(
        IReadOnlyList<Guid> players, int games, int gameSize, Func<Guid, int> score,
        Func<Guid, int>? played = null, IReadOnlyCollection<Guid>? current = null, IReadOnlyCollection<Guid>? forced = null)
    {
        if (games <= 0)
            return (new(), players.ToList());

        var playing = games * gameSize;
        List<List<Guid>> groups;
        List<Guid> reserve;
        if (playing >= players.Count && games == 1)
        {
            groups = [players.ToList()];
            reserve = [];
        }
        else
        {
            var (mustPlay, candidates, mustReserve) = SplitByPriority(players, playing, played, forced);
            (groups, reserve) = games == 1 && candidates.Count <= MaxExhaustivePlayers
                ? BestSingleGame(mustPlay, candidates, gameSize, score)
                : SpreadGames(mustPlay, candidates, games, gameSize, score);
            reserve.AddRange(mustReserve);
            current = null;
        }

        var result = groups.Select(g => Balance(g, score, current)).ToList();
        return (result, reserve);
    }

    /// <summary>
    /// Priorité à ceux qui ont le moins joué : en classant les joueurs par parties jouées, ceux qui ont joué moins que
    /// le dernier joueur retenu jouent forcément, ceux qui ont joué plus vont en réserve, et les joueurs à égalité
    /// avec lui se partagent les places restantes (à l'équilibre ou au hasard, selon le jeu).
    /// </summary>
    /// <remarks>
    /// Les joueurs épinglés (<paramref name="forced"/>) passent avant tout le monde. S'il y en a plus que de places,
    /// ils se partagent les places (selon la même règle) et tous les autres vont en réserve.
    /// </remarks>
    public static (List<Guid> MustPlay, List<Guid> Candidates, List<Guid> MustReserve) SplitByPriority(
        IReadOnlyList<Guid> players, int playing, Func<Guid, int>? played, IReadOnlyCollection<Guid>? forced = null)
    {
        var pinned = forced is null ? new List<Guid>() : players.Where(forced.Contains).ToList();
        if (pinned.Count == 0)
            return SplitByPlayed(players, playing, played);

        var others = players.Where(p => !forced!.Contains(p)).ToList();
        if (pinned.Count >= playing)
        {
            var (mustPlayPinned, candidatesPinned, reservePinned) = SplitByPlayed(pinned, playing, played);
            reservePinned.AddRange(others);
            return (mustPlayPinned, candidatesPinned, reservePinned);
        }

        var (mustPlay, candidates, mustReserve) = SplitByPlayed(others, playing - pinned.Count, played);
        return (pinned.Concat(mustPlay).ToList(), candidates, mustReserve);
    }

    private static (List<Guid> MustPlay, List<Guid> Candidates, List<Guid> MustReserve) SplitByPlayed(
        IReadOnlyList<Guid> players, int playing, Func<Guid, int>? played)
    {
        if (played is null || playing >= players.Count)
            return ([], players.ToList(), []);
        if (playing <= 0)
            return ([], [], players.ToList());

        var threshold = players.Select(played).Order().ElementAt(playing - 1);
        return (players.Where(p => played(p) < threshold).ToList(),
                players.Where(p => played(p) == threshold).ToList(),
                players.Where(p => played(p) > threshold).ToList());
    }

    /// <summary>
    /// Une partie unique : les joueurs prioritaires jouent, et parmi les candidats on choisit ceux qui donnent
    /// le meilleur équilibre possible ; les autres candidats vont en réserve.
    /// </summary>
    private static (List<List<Guid>>, List<Guid>) BestSingleGame(
        IReadOnlyList<Guid> mustPlay, IReadOnlyList<Guid> candidates, int gameSize, Func<Guid, int> score)
    {
        var need = gameSize - mustPlay.Count;
        var c = candidates.Count;
        var candidateScores = candidates.Select(score).ToArray();
        var subset = new int[gameSize];
        mustPlay.Select(score).ToArray().CopyTo(subset, 0);
        var candidatesFound = new List<(int Mask, int Diff)>();

        for (var mask = 0; mask < 1 << c; mask++)
        {
            if (BitOperations.PopCount((uint)mask) != need)
                continue;
            var k = mustPlay.Count;
            for (var i = 0; i < c; i++)
                if ((mask & (1 << i)) != 0)
                    subset[k++] = candidateScores[i];
            candidatesFound.Add((mask, BestDiff(subset)));
        }

        var best = candidatesFound.Min(x => x.Diff);
        var near = candidatesFound.Where(x => x.Diff <= best + Tolerance).ToList();
        var chosen = near[System.Random.Shared.Next(near.Count)].Mask;

        var game = mustPlay.ToList();
        var reserve = new List<Guid>();
        for (var i = 0; i < c; i++)
            ((chosen & (1 << i)) != 0 ? game : reserve).Add(candidates[i]);
        return ([game], reserve);
    }

    /// <summary>
    /// Plusieurs parties : recherche locale (échanges entre parties et réserve) avec quelques départs au hasard.
    /// Les joueurs prioritaires ne passent jamais en réserve.
    /// </summary>
    private static (List<List<Guid>>, List<Guid>) SpreadGames(
        IReadOnlyList<Guid> mustPlay, IReadOnlyList<Guid> candidates, int games, int gameSize, Func<Guid, int> score)
    {
        var playing = games * gameSize;
        var n = mustPlay.Count + candidates.Count;
        var locked = mustPlay.ToHashSet();
        var rng = System.Random.Shared;
        int Group(int position) => position < playing ? position / gameSize : -1; // -1 = réserve

        Guid[]? bestOrder = null;
        var bestCost = int.MaxValue;
        for (var restart = 0; restart < 6; restart++)
        {
            // Départ : les prioritaires et des candidats au hasard jouent, mélangés entre les parties.
            var shuffledCandidates = candidates.ToArray();
            rng.Shuffle(shuffledCandidates);
            var onField = mustPlay.Concat(shuffledCandidates.Take(playing - mustPlay.Count)).ToArray();
            rng.Shuffle(onField);
            var order = onField.Concat(shuffledCandidates.Skip(playing - mustPlay.Count)).ToArray();

            var values = order.Select(score).ToArray();
            var costs = Enumerable.Range(0, games).Select(g => BestDiff(values.AsSpan(g * gameSize, gameSize))).ToArray();

            for (var iteration = 0; iteration < 300 * n; iteration++)
            {
                int i = rng.Next(n), j = rng.Next(n);
                int gi = Group(i), gj = Group(j);
                if (gi == gj)
                    continue;
                // Un joueur prioritaire ne part pas en réserve.
                if ((gj < 0 && locked.Contains(order[i])) || (gi < 0 && locked.Contains(order[j])))
                    continue;

                (order[i], order[j]) = (order[j], order[i]);
                (values[i], values[j]) = (values[j], values[i]);
                var ci = gi < 0 ? 0 : BestDiff(values.AsSpan(gi * gameSize, gameSize));
                var cj = gj < 0 ? 0 : BestDiff(values.AsSpan(gj * gameSize, gameSize));
                var before = (gi < 0 ? 0 : costs[gi]) + (gj < 0 ? 0 : costs[gj]);
                if (ci + cj <= before)
                {
                    if (gi >= 0) costs[gi] = ci;
                    if (gj >= 0) costs[gj] = cj;
                }
                else
                {
                    (order[i], order[j]) = (order[j], order[i]);
                    (values[i], values[j]) = (values[j], values[i]);
                }
            }

            var total = costs.Sum();
            if (total < bestCost)
            {
                bestCost = total;
                bestOrder = order;
            }
        }

        var groups = Enumerable.Range(0, games).Select(g => bestOrder!.Skip(g * gameSize).Take(gameSize).ToList()).ToList();
        return (groups, bestOrder!.Skip(playing).ToList());
    }

    /// <summary>Plus petit écart (points cumulés) entre deux moitiés de ce groupe.</summary>
    private static int BestDiff(ReadOnlySpan<int> scores)
    {
        var n = scores.Length;
        var half = n / 2;
        var total = 0;
        foreach (var v in scores)
            total += v;

        var best = int.MaxValue;
        foreach (var mask in HalfMasks(n, half))
        {
            var sumA = 0;
            for (var i = 0; i < n; i++)
                if ((mask & (1 << i)) != 0)
                    sumA += scores[i];
            var diff = Math.Abs(total - 2 * sumA);
            if (diff < best)
                best = diff;
        }
        return best;
    }

    private static readonly Dictionary<(int, int), int[]> HalfMaskCache = new();

    /// <summary>Masques de <paramref name="half"/> joueurs parmi <paramref name="n"/>, joueur 0 inclus (chaque coupe une seule fois).</summary>
    private static int[] HalfMasks(int n, int half)
    {
        lock (HalfMaskCache)
        {
            if (!HalfMaskCache.TryGetValue((n, half), out var masks))
            {
                masks = Enumerable.Range(0, 1 << n)
                    .Where(m => (m & 1) == 1 && BitOperations.PopCount((uint)m) == half)
                    .ToArray();
                HalfMaskCache[(n, half)] = masks;
            }
            return masks;
        }
    }

    /// <summary>Masque de l'équipe contenant le joueur 0 (même convention que la recherche).</summary>
    private static int? NormalizedMask(IReadOnlyList<Guid> players, IReadOnlyCollection<Guid> team)
    {
        var set = team.ToHashSet();
        var mask = 0;
        for (var i = 0; i < players.Count; i++)
            if (set.Contains(players[i]))
                mask |= 1 << i;
        if ((mask & 1) == 0)
            mask = ((1 << players.Count) - 1) & ~mask;
        return mask;
    }

    private static (List<Guid>, List<Guid>) Greedy(IReadOnlyList<Guid> players, Func<Guid, int> score)
    {
        var teamA = new List<Guid>();
        var teamB = new List<Guid>();
        int sumA = 0, sumB = 0, half = players.Count / 2;
        foreach (var id in players.OrderByDescending(score))
        {
            var toA = teamB.Count >= players.Count - half || (teamA.Count < half && sumA <= sumB);
            if (toA) { teamA.Add(id); sumA += score(id); }
            else { teamB.Add(id); sumB += score(id); }
        }
        return (teamA, teamB);
    }
}
