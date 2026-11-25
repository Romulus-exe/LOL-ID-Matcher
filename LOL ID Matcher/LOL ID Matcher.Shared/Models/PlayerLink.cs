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
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string RiotId => $"{GameName}#{TagLine}";
}
