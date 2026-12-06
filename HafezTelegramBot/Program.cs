using System.Net;

// Where config, posts.json and logs live. Normally the folder you start the app from; when a scheduler
// starts it from some other folder (e.g. C:\Windows\System32), fall back to the folder of the program itself.
var root = File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"))
    ? Directory.GetCurrentDirectory()
    : AppContext.BaseDirectory;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = root });

// Load user secrets in any environment, so `dotnet run` finds the token set with `dotnet user-secrets`
builder.Configuration.AddUserSecrets<Program>(optional: true);

builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(root, "logs")));

builder.Services.Configure<BotOptions>(builder.Configuration.GetSection("Bot"));

// All HTTP traffic to the website: browser-like headers, compression, sane timeout
var userAgent = builder.Configuration["Bot:UserAgent"] ?? "Mozilla/5.0 (compatible; HafezChannelBot/1.0)";
builder.Services.ConfigureHttpClientDefaults(h =>
{
    h.ConfigureHttpClient(c =>
    {
        c.Timeout = TimeSpan.FromSeconds(30);
        c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fa,en;q=0.8");
    });
    h.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });
});
builder.Services.AddHttpClient<Scraper>();
builder.Services.AddHttpClient<TelegramPoster>();

var dataFile = builder.Configuration["Bot:DataFile"];
if (string.IsNullOrWhiteSpace(dataFile))
    dataFile = Path.Combine(root, "posts.json");
builder.Services.AddSingleton(new JsonPostStore(dataFile));

builder.Services.AddHostedService<Worker>();

// Scheduled mode: make sure two runs never overlap (that could post the same item twice)
FileStream? runLock = null;
if (builder.Configuration.GetValue<bool>("Bot:RunOnce") && !builder.Configuration.GetValue<bool>("Bot:DryRun"))
{
    try
    {
        runLock = new FileStream(Path.Combine(root, "bot.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    catch (IOException)
    {
        Console.WriteLine("Another run is still in progress, exiting.");
        return;
    }
}

builder.Build().Run();
runLock?.Dispose();
