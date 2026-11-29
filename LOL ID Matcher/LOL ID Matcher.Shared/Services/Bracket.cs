namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Duel 1v1 du tableau. Au premier tour, un joueur absent signifie « exempt ».</summary>
public sealed class BracketMatch
{
    public Guid? PlayerA { get; internal set; }
    public Guid? PlayerB { get; internal set; }
    public Guid? Winner { get; internal set; }

    /// <summary>Un seul joueur au premier tour : il passe directement.</summary>
    public bool IsBye { get; internal set; }

    public bool IsReady => PlayerA is not null && PlayerB is not null;
}

/// <summary>Tournoi à élimination directe (tableau à la taille de la puissance de 2 supérieure, avec exempts).</summary>
public sealed class Bracket
{
    private Bracket(IReadOnlyList<IReadOnlyList<BracketMatch>> rounds) => Rounds = rounds;

    /// <summary>Tours, du premier à la finale.</summary>
    public IReadOnlyList<IReadOnlyList<BracketMatch>> Rounds { get; }

    public Guid? Champion => Rounds[^1][0].Winner;

    public bool HasResults => Rounds.SelectMany(r => r).Any(m => m.Winner is not null && !m.IsBye);

    /// <summary>Place les joueurs au hasard. Les exempts éventuels sont répartis dans le tableau.</summary>
    public static Bracket Create(IReadOnlyList<Guid> players)
    {
        if (players.Count < 2)
            throw new ArgumentException("Il faut au moins 2 joueurs.", nameof(players));

        var size = 2;
        while (size < players.Count)
            size *= 2;

        var shuffled = players.ToArray();
        Random.Shared.Shuffle(shuffled);

        var matchCount = size / 2;
        var byes = size - players.Count;
        // Duels qui reçoivent un exempt, espacés régulièrement dans le tableau.
        var byeMatches = Enumerable.Range(0, byes).Select(k => k * matchCount / byes).ToHashSet();

        var first = new List<BracketMatch>();
        var next = 0;
        for (var i = 0; i < matchCount; i++)
        {
            var match = new BracketMatch { PlayerA = shuffled[next++] };
            if (byeMatches.Contains(i))
                match.IsBye = true;
            else
                match.PlayerB = shuffled[next++];
            first.Add(match);
        }

        var rounds = new List<List<BracketMatch>> { first };
        for (var count = matchCount / 2; count >= 1; count /= 2)
            rounds.Add(Enumerable.Range(0, count).Select(_ => new BracketMatch()).ToList());

        var bracket = new Bracket(rounds.Cast<IReadOnlyList<BracketMatch>>().ToList());
        bracket.Recompute();
        return bracket;
    }

    /// <summary>Désigne le vainqueur d'un duel. Recliquer sur le vainqueur annule le résultat.</summary>
    public void ToggleWinner(int round, int index, Guid player)
    {
        var match = Rounds[round][index];
        if (match.IsBye || !match.IsReady || (match.PlayerA != player && match.PlayerB != player))
            return;

        match.Winner = match.Winner == player ? null : player;
        Recompute();
    }

    /// <summary>Fait avancer les vainqueurs et efface les résultats devenus incohérents.</summary>
    private void Recompute()
    {
        foreach (var match in Rounds[0])
            if (match.IsBye)
                match.Winner = match.PlayerA;

        for (var r = 1; r < Rounds.Count; r++)
        {
            for (var i = 0; i < Rounds[r].Count; i++)
            {
                var match = Rounds[r][i];
                var a = Rounds[r - 1][2 * i].Winner;
                var b = Rounds[r - 1][2 * i + 1].Winner;
                // Un des deux joueurs a changé (résultat précédent modifié ou annulé) : le duel est à rejouer.
                if (a != match.PlayerA || b != match.PlayerB)
                    match.Winner = null;
                match.PlayerA = a;
                match.PlayerB = b;
            }
        }
    }

    // ---------- Sauvegarde ----------

    /// <summary>Copie enregistrable du tableau (joueurs, exempts et vainqueurs de chaque duel).</summary>
    public List<List<BracketMatchSnapshot>> ToSnapshot() =>
        Rounds.Select(r => r.Select(m => new BracketMatchSnapshot(m.PlayerA, m.PlayerB, m.Winner, m.IsBye)).ToList()).ToList();

    /// <summary>Recrée un tableau enregistré. Null si les données sont incohérentes.</summary>
    public static Bracket? FromSnapshot(List<List<BracketMatchSnapshot>>? rounds)
    {
        if (rounds is null || rounds.Count == 0 || rounds[^1].Count != 1)
            return null;
        for (var r = 1; r < rounds.Count; r++)
            if (rounds[r - 1].Count != 2 * rounds[r].Count)
                return null;

        var built = rounds
            .Select(r => (IReadOnlyList<BracketMatch>)r.Select(m => new BracketMatch
            {
                PlayerA = m.PlayerA,
                PlayerB = m.PlayerB,
                Winner = m.Winner,
                IsBye = m.IsBye,
            }).ToList())
            .ToList();

        // Seuls les joueurs du premier tour comptent : les tours suivants sont recalculés.
        if (built[0].Any(m => m.PlayerA is null || (m.PlayerB is null) != m.IsBye))
            return null;

        var bracket = new Bracket(built);
        bracket.Recompute();
        return bracket;
    }

    /// <summary>Joueurs placés dans le tableau.</summary>
    public IEnumerable<Guid> Players => Rounds[0].SelectMany(m => new[] { m.PlayerA, m.PlayerB }).OfType<Guid>();

    /// <summary>Nom d'un tour d'après le nombre de duels qu'il contient.</summary>
    public static string RoundName(int matchCount, int roundNumber) => matchCount switch
    {
        1 => "Finale",
        2 => "Demi-finales",
        4 => "Quarts de finale",
        8 => "Huitièmes de finale",
        16 => "Seizièmes de finale",
        _ => $"Tour {roundNumber}",
    };
}

public sealed record BracketMatchSnapshot(Guid? PlayerA, Guid? PlayerB, Guid? Winner, bool IsBye);
