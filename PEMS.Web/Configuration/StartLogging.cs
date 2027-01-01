using PEMS.Shared.Configuration;
using Serilog;
using Serilog.Events;

namespace PEMS.Web.Configuration;

/// <summary>The settings files and the log: the first step of a start, because everything after it reads the one and writes to the other.</summary>
public static class StartLogging
{
    public static void AddPemsLogging(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var files = configuration.AddPemsEnvFiles(builder.Environment.EnvironmentName, builder.Environment.ContentRootPath);
        var folders = DataFolders.Of(configuration);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Is(Enum.Parse<LogEventLevel>(configuration.Required("Serilog:MinimumLevel"), ignoreCase: true))
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(
                folders.PathOf(configuration.Required("Serilog:File:Path"), Directory.GetCurrentDirectory()),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: configuration.RequiredInt("Serilog:File:RetainedFiles"))
            .CreateLogger();
        builder.Host.UseSerilog();

        Log.Information("PEMS {Build} starts", ProductBuild.Of(typeof(StartLogging).Assembly));

        foreach (var set in files)
            Log.Information("Settings loaded for environment '{Env}' from {Files}{Secrets}",
                set.EnvName, string.Join(", ", set.LoadedFiles.Select(Path.GetFileName)),
                set.SecretsFileFound ? "" : " (no secrets file: secrets must come from environment variables)");
        builder.Services.AddSingleton(folders);
        if (folders.Root is not null) Log.Information("Data folder: {Folder}", folders.Root);
        if (folders.Refused() is { Count: > 0 } refused)
            throw new InvalidOperationException("The data folder cannot be used. Give the account of this program the right to change these folders, then start "
                + "it again: " + string.Join("; ", refused.Select(r => $"{r.Key} ({r.Value})")));
    }
}
