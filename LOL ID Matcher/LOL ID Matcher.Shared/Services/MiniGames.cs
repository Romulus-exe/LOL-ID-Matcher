using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

/// <param name="ShortName">Nom lisible (sans lettres décoratives) pour les boutons.</param>
/// <param name="Requirement">Nombre de joueurs attendu, affiché à l'utilisateur.</param>
public record MiniGame(string Id, string Title, string Emoji, string ShortName, string Description, string Requirement);

/// <summary>Adéquation d'un nombre de joueurs à un mini-jeu.</summary>
public enum CountFit
{
    /// <summary>Pas assez (ou mauvais nombre) : impossible de lancer le jeu.</summary>
    Invalid,
    /// <summary>Jouable, mais des joueurs restent en réserve.</summary>
    Possible,
    /// <summary>Nombre idéal : tout le monde joue.</summary>
    Optimal,
}

/// <summary>Parties à créer avec un nombre de joueurs donné.</summary>
/// <param name="GameSizes">Nombre de joueurs de chaque partie (vide = impossible).</param>
/// <param name="Reserve">Joueurs laissés en réserve.</param>
public sealed record GamePlan(IReadOnlyList<int> GameSizes, int Reserve)
{
    public bool IsValid => GameSizes.Count > 0;
    public int Games => GameSizes.Count;
}

/// <summary>Catalogue des mini-jeux.</summary>
public static class MiniGames
{
    public const string OugaBougaId = "ouga-bouga-machette";
    public const string DodgeballId = "dodgeball";
    public const string RandomFiveId = "5v5-aleatoire";

    public static readonly IReadOnlyList<MiniGame> All =
    [
        new(OugaBougaId, "Ouga Bouga Machette", "🪓", "Ouga Bouga Machette",
            "Préparez vos meilleurs muscles et vos plus belles coiffures, c'est l'heure d'entrer dans l'arène. " +
            "Pas de chichi, pas de farm, juste de la tôle froissée et du sang.",
            "Dès 4 joueurs (idéal : 4, 8, 16…)"),
        new(DodgeballId, "Dodgeball", "🏃🏻‍♀️", "Dodgeball",
            "Oubliez les muscles, place à la souplesse. Cette fois, on danse entre les projectiles. " +
            "Amis des hitbox douteuses, bon courage : il va falloir slalomer pour survivre.",
            "1v5 ou 5v5"),
        new(RandomFiveId, "5v5 Aléatoire", "🎴", "5v5 Aléatoire",
            "Et si on pimentait un peu le 5v5 classique en le mixant avec un des principes de l'ARAM ? " +
            "C'est le moment de montrer votre capacité d'adaptation pour prouver que ce n'est pas le champion qui fait la différence !",
            "10 joueurs par partie"),
    ];

    public static MiniGame? Find(string? id) => id is null ? null : All.FirstOrDefault(g => g.Id == id);

    /// <summary>Taille d'une partie de Dodgeball en 1v5 et en 5v5.</summary>
    public const int OneVsFiveSize = 6;
    public const int FiveVsFiveSize = 10;

    /// <summary>Parties possibles avec ce nombre de joueurs, et joueurs en réserve.</summary>
    public static GamePlan Plan(string gameId, int count)
    {
        switch (gameId)
        {
            case OugaBougaId:
                // Tableau parfait (2, 4, 8, 16…) ou, dès 4 joueurs, tableau incomplet avec des exempts au premier tour.
                return IsPerfectBracket(count) || count >= 4 ? new([count], 0) : new([], count);

            case RandomFiveId:
            {
                var games = count / FiveVsFiveSize;
                return new(Enumerable.Repeat(FiveVsFiveSize, games).ToList(), count - games * FiveVsFiveSize);
            }

            case DodgeballId:
            {
                // Le plus de joueurs possible sur le terrain ; à égalité, le moins de parties (plus de 5v5).
                (int Tens, int Sixes, int Used)? best = null;
                for (var tens = 0; tens * FiveVsFiveSize <= count; tens++)
                {
                    var sixes = (count - tens * FiveVsFiveSize) / OneVsFiveSize;
                    var used = tens * FiveVsFiveSize + sixes * OneVsFiveSize;
                    if (best is null || used > best.Value.Used ||
                        (used == best.Value.Used && tens + sixes < best.Value.Tens + best.Value.Sixes))
                        best = (tens, sixes, used);
                }
                var b = best!.Value;
                var sizes = Enumerable.Repeat(FiveVsFiveSize, b.Tens).Concat(Enumerable.Repeat(OneVsFiveSize, b.Sixes)).ToList();
                return new(sizes, count - b.Used);
            }

            default:
                return new([], count);
        }
    }

    /// <summary>Impossible, jouable (réserve ou tableau incomplet), ou nombre idéal.</summary>
    public static CountFit Fit(string gameId, int count)
    {
        var plan = Plan(gameId, count);
        if (!plan.IsValid)
            return CountFit.Invalid;
        if (gameId == OugaBougaId)
            return IsPerfectBracket(count) ? CountFit.Optimal : CountFit.Possible;
        return plan.Reserve == 0 ? CountFit.Optimal : CountFit.Possible;
    }

    /// <summary>2, 4, 8, 16… joueurs : chaque tour du tableau est complet, sans exempt.</summary>
    public static bool IsPerfectBracket(int count) => count >= 2 && System.Numerics.BitOperations.IsPow2(count);

    /// <summary>Joueurs exemptés du premier tour (ils passent directement au deuxième).</summary>
    public static int BracketByes(int count) =>
        count < 2 ? 0 : (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)count) - count;

    /// <summary>Vrai si le jeu peut se lancer avec ce nombre de joueurs (éventuellement avec une réserve).</summary>
    public static bool AcceptsCount(string gameId, int count) => Fit(gameId, count) != CountFit.Invalid;

    /// <summary>Règle du nombre de joueurs (affichée quand le jeu n'est pas jouable).</summary>
    public static string CountRule(string gameId) => gameId switch
    {
        OugaBougaId => "Il faut au moins 4 joueurs (2, 4, 8, 16… pour un tableau parfait)",
        DodgeballId => "Il faut au moins 6 joueurs (6 par partie en 1v5, 10 en 5v5)",
        RandomFiveId => "Il faut au moins 10 joueurs (10 par partie)",
        _ => "",
    };

    /// <summary>Résumé de ce qu'on peut faire avec ce nombre de joueurs, ex. « 2 parties · 5 en réserve ».</summary>
    public static string DescribePlan(string gameId, int count)
    {
        var plan = Plan(gameId, count);
        if (!plan.IsValid)
            return CountRule(gameId);
        if (gameId == OugaBougaId)
        {
            var byes = BracketByes(count);
            return byes == 0
                ? $"Tableau parfait de {count} joueurs"
                : $"Tableau incomplet · {byes} exempt{(byes > 1 ? "s" : "")} au 1er tour";
        }

        var text = plan.Games == 1 ? "1 partie" : $"{plan.Games} parties";
        if (gameId == DodgeballId)
            text += " (" + string.Join(", ", plan.GameSizes.Select(size => size == OneVsFiveSize ? "1v5" : "5v5")) + ")";
        return plan.Reserve == 0 ? text : $"{text} · {plan.Reserve} en réserve";
    }

    /// <summary>Nom affiché d'un joueur dans les mini-jeux : pseudo Discord, sinon pseudo Riot.</summary>
    public static string DisplayName(PlayerLink player) =>
        string.IsNullOrWhiteSpace(player.Discord) ? player.GameName : player.Discord;
}
