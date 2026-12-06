namespace LOL_ID_Matcher.Shared.Services;

/// <summary>
/// Respecte les limites de requêtes de l'API Riot pour la clé (par défaut celles d'une clé de développement :
/// 20 par seconde et 100 par 2 minutes). Les limites réelles sont relues dans l'en-tête X-App-Rate-Limit des réponses.
/// Plutôt que d'échouer, chaque requête attend son tour.
/// </summary>
public sealed class RiotRateLimiter
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<DateTime> _sent = new();
    private (int Count, TimeSpan Window)[] _limits = [(20, TimeSpan.FromSeconds(1)), (100, TimeSpan.FromSeconds(120))];

    /// <summary>Attend qu'une requête puisse partir sans dépasser les limites, puis la compte.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var now = DateTime.UtcNow;
                var longest = _limits.Max(l => l.Window);
                _sent.RemoveAll(t => now - t >= longest);

                var wait = TimeSpan.Zero;
                foreach (var (count, window) in _limits)
                {
                    var inWindow = _sent.Where(t => now - t < window).ToList(); // du plus ancien au plus récent
                    if (inWindow.Count >= count)
                    {
                        // Il faut que la plus ancienne requête « en trop » sorte de la fenêtre.
                        var until = inWindow[inWindow.Count - count] + window;
                        if (until - now > wait)
                            wait = until - now;
                    }
                }

                if (wait <= TimeSpan.Zero)
                {
                    _sent.Add(now);
                    return;
                }
                await Task.Delay(wait + TimeSpan.FromMilliseconds(50), cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Lit l'en-tête X-App-Rate-Limit (ex. « 20:1,100:120 ») pour suivre les vraies limites de la clé.</summary>
    public void UpdateLimits(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
            return;
        var limits = new List<(int, TimeSpan)>();
        foreach (var part in header.Split(','))
        {
            var pieces = part.Split(':');
            if (pieces.Length == 2 && int.TryParse(pieces[0], out var count) && int.TryParse(pieces[1], out var seconds) &&
                count > 0 && seconds > 0)
                limits.Add((count, TimeSpan.FromSeconds(seconds)));
        }
        if (limits.Count > 0)
            _limits = limits.ToArray();
    }
}
