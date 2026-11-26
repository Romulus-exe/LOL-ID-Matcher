using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

/// <param name="Code">Code stocké et utilisé dans le nom de l'image : abeille_{Code}.png</param>
/// <param name="RiotTier">Valeur renvoyée par l'API Riot (league-v4).</param>
/// <param name="Color">Couleur du rang (bordure et fond de la pastille de filtre).</param>
public record RankTier(string Code, string Label, string? RiotTier, bool HasDivisions, string Color);

public static class Ranks
{
    public static readonly IReadOnlyList<RankTier> All =
    [
        new("nonclasse", "Non classé", null, false, "#7d7d7d"),
        new("fer", "Fer", "IRON", true, "#6e625c"),
        new("bronze", "Bronze", "BRONZE", true, "#9a5b3f"),
        new("argent", "Argent", "SILVER", true, "#7f919e"),
        new("or", "Or", "GOLD", true, "#c89b3c"),
        new("platine", "Platine", "PLATINUM", true, "#2e9e94"),
        new("emeraude", "Émeraude", "EMERALD", true, "#21945a"),
        new("diamant", "Diamant", "DIAMOND", true, "#4f74d9"),
        new("maitre", "Maître", "MASTER", false, "#9b4fc0"),
        new("grandmaitre", "Grand Maître", "GRANDMASTER", false, "#c0392b"),
        new("challenger", "Challenger", "CHALLENGER", false, "#d9a21b"),
    ];

    public static readonly IReadOnlyList<string> Divisions = ["IV", "III", "II", "I"];

    public static RankTier? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(r => r.Code == code);

    public static RankTier? FromRiot(string? riotTier) =>
        riotTier is null ? null : All.FirstOrDefault(r => string.Equals(r.RiotTier, riotTier, StringComparison.OrdinalIgnoreCase));

    /// <summary>Images à déposer dans LOL ID Matcher.Shared/wwwroot/images/rangs/</summary>
    public static string ImageUrl(RankTier tier) => $"_content/LOL_ID_Matcher.Shared/images/rangs/abeille_{tier.Code}.png";

    /// <summary>Ex. « Or II · 45 LP », « Maître · 120 LP », « Non classé ».</summary>
    public static string Describe(PlayerLink player)
    {
        var tier = Find(player.RankTier);
        if (tier is null)
            return "";

        var text = tier.Label;
        if (tier.HasDivisions && !string.IsNullOrEmpty(player.RankDivision))
            text += " " + player.RankDivision;
        if (tier.RiotTier is not null && player.LeaguePoints is { } lp)
            text += $" · {lp} LP";
        return text;
    }
}
