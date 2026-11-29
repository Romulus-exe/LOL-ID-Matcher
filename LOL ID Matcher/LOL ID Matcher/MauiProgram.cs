using Microsoft.Extensions.Logging;
using LOL_ID_Matcher.Shared.Services;
using LOL_ID_Matcher.Services;

namespace LOL_ID_Matcher;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        // Add device-specific services used by the LOL_ID_Matcher.Shared project
        builder.Services.AddSingleton<IFormFactor, FormFactor>();

        // Données stockées dans le dossier de l'application (Windows : %LOCALAPPDATA%\...\players.json)
        builder.Services.AddSingleton<IPlayerStore>(
            new JsonFilePlayerStore(Path.Combine(FileSystem.AppDataDirectory, "players.json")));

        // Vérification des Riot ID via l'API Riot (clé saisie dans l'appli, stockée à côté des données)
        builder.Services.AddSingleton<IRiotAccountService>(new RiotAccountService(
            new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
            Path.Combine(FileSystem.AppDataDirectory, "riot-api-key.txt")));

        // Joueurs inscrits aux mini-jeux et parties en cours, enregistrés à côté des joueurs
        builder.Services.AddSingleton(new MiniGameSession(Path.Combine(FileSystem.AppDataDirectory, "mini-games.json")));

        builder.Services.AddMauiBlazorWebView();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
