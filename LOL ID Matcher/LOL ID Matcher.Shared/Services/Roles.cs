namespace LOL_ID_Matcher.Shared.Services;

/// <param name="Code">Code stocké sur le joueur (et nom de l'icône : role-{Code}).</param>
public record LaneRole(string Code, string Label);

/// <summary>Les cinq rôles d'une partie classée.</summary>
public static class Roles
{
    public static readonly IReadOnlyList<LaneRole> All =
    [
        new("top", "Top"),
        new("jungle", "Jungle"),
        new("mid", "Mid"),
        new("adc", "ADC"),
        new("support", "Support"),
    ];

    public static LaneRole? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(r => r.Code == code);
}
