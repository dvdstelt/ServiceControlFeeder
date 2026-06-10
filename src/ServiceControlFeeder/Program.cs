using Microsoft.Extensions.Options;
using NServiceBus.Logging;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Flood;
using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Simulation;
using ServiceControlFeeder.Web;

// Keep NServiceBus' own logging to warnings so the console stays readable.
LogManager.Use<DefaultFactory>().Level(NServiceBus.Logging.LogLevel.Warn);

var floodOptions = FloodOptions.Parse(args);
if (floodOptions is not null)
{
    return await RunFloodAsync(args, floodOptions);
}

return await RunWebAsync(args);

static async Task<int> RunFloodAsync(string[] args, FloodOptions floodOptions)
{
    // Layering: appsettings.json < appsettings.local.json (gitignored) <
    // user secrets < environment variables.
    var configuration = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: false)
        .AddJsonFile("appsettings.local.json", optional: true)
        .AddUserSecrets<Program>(optional: true)
        .AddEnvironmentVariables()
        .Build();

    var config = configuration.GetSection(FeederConfig.SectionName).Get<FeederConfig>() ?? new FeederConfig();

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    try
    {
        return await FloodRunner.RunAsync(config, floodOptions, cts.Token);
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Flood cancelled.");
        return 1;
    }
}

static async Task<int> RunWebAsync(string[] args)
{
    var builder = WebApplication.CreateBuilder(args);

    // Secrets live outside the repo: appsettings.local.json (gitignored) and user
    // secrets override appsettings.json; environment variables stay strongest.
    builder.Configuration
        .AddJsonFile("appsettings.local.json", optional: true, reloadOnChange: true)
        .AddUserSecrets<Program>(optional: true)
        .AddEnvironmentVariables();

    builder.Services.Configure<FeederConfig>(builder.Configuration.GetSection(FeederConfig.SectionName));

    // PORT (env var, e.g. from a container host) wins over Web:Port from appsettings.
    var port = builder.Configuration.GetValue<int?>("PORT") ?? builder.Configuration.GetValue("Web:Port", 8080);
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

    // Shared singletons.
    builder.Services.AddSingleton<Stats>();
    builder.Services.AddSingleton(sp =>
        new SimulationState(sp.GetRequiredService<IOptions<FeederConfig>>().Value));
    builder.Services.AddSingleton<EndpointHost>();
    builder.Services.AddSingleton<FloodCoordinator>();
    builder.Services.AddSingleton<SnapshotHolder>();

    // Hosted services start in registration order: endpoints first, then the feed.
    builder.Services.AddHostedService(sp => sp.GetRequiredService<EndpointHost>());
    builder.Services.AddHostedService<LoadGenerator>();
    builder.Services.AddHostedService<StatsBroadcaster>();

    builder.Services.AddSignalR();

    var app = builder.Build();

    app.UseDefaultFiles();
    app.UseStaticFiles();

    app.MapFeederApi();
    app.MapHub<StatsHub>("/hubs/stats");

    var transport = app.Services.GetRequiredService<IOptions<FeederConfig>>().Value.Transport;
    app.Logger.LogInformation("ServiceControl Feeder dashboard on http://localhost:{Port} (transport: {Transport})", port, transport);

    await app.RunAsync();
    return 0;
}

// Exposes the auto-generated Program class so AddUserSecrets<Program>() can
// locate the UserSecretsId baked into this assembly.
public partial class Program;
