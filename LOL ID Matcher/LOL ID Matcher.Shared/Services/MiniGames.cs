using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

/// <param name="ShortName">Nom lisible (sans lettres décoratives) pour les boutons.</param>
/// <param name="Requirement">Nombre de joueurs attendu, affiché à l'utilisateur.</param>
/// <param name="Category">Onglet qui affiche le jeu : <see cref="MiniGames.MiniGamesCategory"/> ou <see cref="MiniGames.TournamentsCategory"/>.</param>
public record MiniGame(string Id, string Title, string Emoji, string ShortName, string Description, string Requirement,
    string Category = MiniGames.MiniGamesCategory);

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
    public const string ClassicFiveId = "5v5";
    public const string ClashId = "clash";
    public const string ClashAramId = "clash-aram";

    public const string MiniGamesCategory = "Mini-jeux";
    public const string TournamentsCategory = "Tournois";

    /// <summary>Adresse de l'onglet qui affiche ce jeu (Mini-jeux ou Tournois).</summary>
    public static string PageFor(string gameId) =>
        Find(gameId)?.Category == TournamentsCategory ? "tournois" : "mini-jeux";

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
        new(ClassicFiveId, "5v5", "⚔️", "5v5",
            "Le 5v5 classique entre amis : des équipes au niveau équilibré, et si tu le souhaites, chacun à son rôle. " +
            "Les rôles tournent pour que ce ne soit pas toujours le même qui joue hors rôle.",
            "10 joueurs par partie"),
        new(RandomFiveId, "5v5 Aléatoire", "🎴", "5v5 Aléatoire",
            "Et si on pimentait un peu le 5v5 classique en le mixant avec un des principes de l'ARAM ? " +
            "C'est le moment de montrer votre capacité d'adaptation pour prouver que ce n'est pas le champion qui fait la différence !",
            "10 joueurs par partie"),
        new(ClashId, "Clash", "🏆", "Clash",
            "Le tournoi de League of Legends. Le plus de joueurs possible en équipes de 5, avec des coéquipiers " +
            "de rang le plus proche possible, chacun à son rôle principal quand c'est possible : à vous de décrocher la coupe.",
            "5 joueurs par équipe", TournamentsCategory),
        new(ClashAramId, "Clash ARAM", "❄️", "Clash ARAM",
            "Le Clash version ARAM : pas de rôle, une seule voie et du chaos. Le plus de joueurs possible en équipes de 5, " +
            "avec des coéquipiers de rang le plus proche possible.",
            "5 joueurs par équipe", TournamentsCategory),
    ];

    /// <summary>Tournois Clash (équipes de 5, rang proche entre coéquipiers, joueurs en trop « sans équipe »).</summary>
    public static bool IsClash(string gameId) => gameId is ClashId or ClashAramId;

    /// <summary>Jeux qui se jouent en équipes : on peut y lier deux joueurs.</summary>
    public static bool HasTeams(string gameId) => IsFiveVsFive(gameId) || gameId == DodgeballId || IsClash(gameId);

    /// <summary>Parties de 5v5 équilibrées sur le niveau : 5v5 Aléatoire et 5v5.</summary>
    public static bool IsFiveVsFive(string gameId) => gameId is RandomFiveId or ClassicFiveId;

    /// <summary>
    /// Jeux avec une réserve gérée (épingles, priorité à ceux qui ont le moins joué, suivi des participations).
    /// Pas Clash : le but y est de faire jouer le plus de monde, les joueurs en trop sont seulement « sans équipe ».
    /// </summary>
    public static bool HasReserve(string gameId) => IsFiveVsFive(gameId) || gameId == DodgeballId;

    /// <summary>Jeux où chaque joueur reçoit un rôle (suivi des rôles joués, rôle principal obligatoire).</summary>
    public static bool TracksRoles(string gameId) => gameId == ClassicFiveId;

    /// <summary>Suivi des parties jouées (bouton « Partie jouée », panneau Participations).</summary>
    public static bool TracksParticipation(string gameId) => !IsClash(gameId);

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

            case ClashId:
            case ClashAramId:
            {
                var teams = count / TeamBalancer.ClashTeamSize;
                return new(Enumerable.Repeat(TeamBalancer.ClashTeamSize, teams).ToList(), count - teams * TeamBalancer.ClashTeamSize);
            }

            case RandomFiveId:
            case ClassicFiveId:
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
        RandomFiveId or ClassicFiveId => "Il faut au moins 10 joueurs (10 par partie)",
        ClashId or ClashAramId => "Il faut au moins 5 joueurs (5 par équipe)",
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

        var text = IsClash(gameId)
            ? (plan.Games == 1 ? "1 équipe" : $"{plan.Games} équipes")
            : (plan.Games == 1 ? "1 partie" : $"{plan.Games} parties");
        if (gameId == DodgeballId)
            text += " (" + string.Join(", ", plan.GameSizes.Select(size => size == OneVsFiveSize ? "1v5" : "5v5")) + ")";
        if (plan.Reserve == 0)
            return text;
        return IsClash(gameId) ? $"{text} · {plan.Reserve} sans équipe" : $"{text} · {plan.Reserve} en réserve";
    }

    /// <summary>Nom affiché d'un joueur dans les mini-jeux : pseudo Discord, sinon pseudo Riot.</summary>
    public static string DisplayName(PlayerLink player) =>
        string.IsNullOrWhiteSpace(player.Discord) ? player.GameName : player.Discord;
}
