using System.Text.Json.Serialization;

namespace LOL_ID_Matcher.Shared.Models;

/// <summary>Association entre un Riot ID (pseudo#tag) et un pseudo Discord.</summary>
public class PlayerLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string GameName { get; set; } = "";
    public string TagLine { get; set; } = "";
    public string Discord { get; set; } = "";
    public string Region { get; set; } = "euw";

    /// <summary>Identifiant permanent Riot (rempli quand le compte a été vérifié via l'API Riot).</summary>
    public string? Puuid { get; set; }

    /// <summary>Coché pour la prochaine partie (5v5).</summary>
    public bool Selected { get; set; }

    /// <summary>Code du rang (voir <see cref="LOL_ID_Matcher.Shared.Services.Ranks"/>), ex. "or". Null = non renseigné.</summary>
    public string? RankTier { get; set; }

    /// <summary>Division : "I" à "IV" (vide pour Maître et au-dessus).</summary>
    public string? RankDivision { get; set; }

    public int? LeaguePoints { get; set; }

    /// <summary>Rôles les plus joués, du principal au secondaire (codes de <see cref="LOL_ID_Matcher.Shared.Services.Roles"/>), 2 au maximum.</summary>
    public List<string> Roles { get; set; } = new();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public string RiotId => $"{GameName}#{TagLine}";
}
