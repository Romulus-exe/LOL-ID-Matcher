using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

/// <summary>Valeur d'un joueur en points, pour équilibrer les équipes.</summary>
/// <param name="Estimated">Vrai si le joueur n'a pas de rang : la valeur est une estimation.</param>
public readonly record struct PlayerScore(int Value, bool Estimated);

/// <summary>
/// Convertit un rang en points : 400 points par palier (Fer IV = 0, Bronze IV = 400…),
/// 100 par division, plus les LP. Maître et au-dessus partent de 2800 + LP.
/// </summary>
public static class Elo
{
    private const int PointsPerTier = 400;
    private const int PointsPerDivision = 100;
    private const int MasterFloor = 2800;

    /// <summary>Valeur par défaut quand personne n'a de rang (Or IV).</summary>
    public const int DefaultScore = 3 * PointsPerTier;

    /// <summary>Points du joueur, ou null s'il n'a pas de rang (non renseigné ou non classé).</summary>
    public static int? Score(PlayerLink player)
    {
        var tier = Ranks.Find(player.RankTier);
        if (tier?.RiotTier is null)
            return null;

        var lp = Math.Max(0, player.LeaguePoints ?? 0);
        if (tier.HasDivisions)
        {
            var tierIndex = RankedTiers.IndexOf(tier);
            var division = Math.Max(0, IndexOf(Ranks.Divisions, player.RankDivision));
            return tierIndex * PointsPerTier + division * PointsPerDivision + Math.Min(lp, 99);
        }

        // Maître, Grand Maître, Challenger : classement aux LP. Planchers indicatifs si les LP manquent.
        var floor = tier.Code switch
        {
            "challenger" => MasterFloor + 500,
            "grandmaitre" => MasterFloor + 200,
            _ => MasterFloor,
        };
        return Math.Max(floor, MasterFloor + lp);
    }

    /// <summary>Points du joueur, avec la valeur de repli pour les joueurs sans rang.</summary>
    public static PlayerScore ScoreOr(PlayerLink player, int fallback) =>
        Score(player) is { } value ? new(value, false) : new(fallback, true);

    /// <summary>Moyenne des joueurs classés du groupe : valeur donnée aux joueurs sans rang.</summary>
    public static int Fallback(IEnumerable<PlayerLink> players)
    {
        var known = players.Select(Score).OfType<int>().ToList();
        return known.Count == 0 ? DefaultScore : (int)Math.Round(known.Average());
    }

    /// <summary>Palier correspondant à une valeur (pour l'icône).</summary>
    public static RankTier TierOf(int score)
    {
        if (score >= MasterFloor)
            return Ranks.Find(score >= MasterFloor + 500 ? "challenger" : score >= MasterFloor + 200 ? "grandmaitre" : "maitre")!;
        return RankedTiers[Math.Clamp(score / PointsPerTier, 0, 6)];
    }

    /// <summary>Rang approximatif d'une valeur, ex. « Or II ».</summary>
    public static string Label(int score)
    {
        var tier = TierOf(score);
        if (!tier.HasDivisions)
            return tier.Label;
        var division = Math.Clamp(score % PointsPerTier / PointsPerDivision, 0, 3);
        return $"{tier.Label} {Ranks.Divisions[division]}";
    }

    // Paliers avec divisions, du Fer au Diamant.
    private static readonly List<RankTier> RankedTiers = Ranks.All.Where(r => r.HasDivisions).ToList();

    private static int IndexOf(IReadOnlyList<string> list, string? value)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == value)
                return i;
        return -1;
    }
}
