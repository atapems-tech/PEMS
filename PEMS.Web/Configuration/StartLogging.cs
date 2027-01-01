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
        var envFiles = configuration.AddPemsEnvFiles(builder.Environment.EnvironmentName, builder.Environment.ContentRootPath);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Is(Enum.Parse<LogEventLevel>(configuration.Required("Serilog:MinimumLevel"), ignoreCase: true))
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(
                configuration.Required("Serilog:File:Path"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: configuration.RequiredInt("Serilog:File:RetainedFiles"))
            .CreateLogger();
        builder.Host.UseSerilog();

        Log.Information("PEMS {Build} starts", ProductBuild.Of(typeof(StartLogging).Assembly));

        if (envFiles is not null)
            Log.Information("Settings loaded for environment '{Env}' from {Files}{Secrets}",
                envFiles.EnvName, string.Join(", ", envFiles.LoadedFiles.Select(Path.GetFileName)),
                envFiles.SecretsFileFound ? "" : " (no secrets file: secrets must come from environment variables)");
    }
}
