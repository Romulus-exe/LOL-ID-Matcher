using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

public static class OpGg
{
    /// <summary>Régions OP.GG (code utilisé dans l'URL, libellé affiché).</summary>
    public static readonly IReadOnlyList<(string Code, string Label)> Regions =
    [
        ("euw", "EUW"),
        ("eune", "EUNE"),
        ("na", "NA"),
        ("kr", "KR"),
        ("jp", "JP"),
        ("br", "BR"),
        ("lan", "LAN"),
        ("las", "LAS"),
        ("oce", "OCE"),
        ("tr", "TR"),
        ("ru", "RU"),
        ("me", "ME"),
        ("sg", "SG"),
        ("tw", "TW"),
        ("vn", "VN"),
    ];

    /// <summary>Ex. : "Le Faker#EUW" → https://op.gg/lol/summoners/euw/Le%20Faker-EUW</summary>
    public static string GetProfileUrl(PlayerLink player)
    {
        var region = string.IsNullOrWhiteSpace(player.Region) ? "euw" : player.Region;
        var gameName = Uri.EscapeDataString(player.GameName.Trim());
        var tag = Uri.EscapeDataString(player.TagLine.Trim());
        return $"https://op.gg/lol/summoners/{region}/{gameName}-{tag}";
    }
}
