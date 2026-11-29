using LOL_ID_Matcher.Web.Components;
using LOL_ID_Matcher.Shared.Services;
using LOL_ID_Matcher.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Add device-specific services used by the LOL_ID_Matcher.Shared project
builder.Services.AddSingleton<IFormFactor, FormFactor>();

// Données stockées dans un fichier JSON local (ex. sur Mac : ~/Library/Application Support/LOL ID Matcher/players.json)
var dataDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "LOL ID Matcher");
builder.Services.AddSingleton<IPlayerStore>(new JsonFilePlayerStore(Path.Combine(dataDir, "players.json")));

// Vérification des Riot ID via l'API Riot (clé saisie dans l'appli, stockée à côté des données)
builder.Services.AddSingleton<IRiotAccountService>(new RiotAccountService(
    new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
    Path.Combine(dataDir, "riot-api-key.txt")));

// Joueurs inscrits aux mini-jeux et parties en cours, enregistrés à côté des joueurs
builder.Services.AddSingleton(new MiniGameSession(Path.Combine(dataDir, "mini-games.json")));

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(
        typeof(LOL_ID_Matcher.Shared._Imports).Assembly);

app.Run();
