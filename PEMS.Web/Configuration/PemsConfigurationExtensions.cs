using PEMS.Shared.Configuration;

namespace PEMS.Web.Configuration;

public static class PemsConfigurationExtensions
{
    /// <summary>Adds the settings files as a configuration source. Precedence (low to high): appsettings.json &lt; env/&lt;name&gt;.env &lt;
    /// env/&lt;name&gt;.secrets.env &lt; settings and secrets of the data folder (<see cref="DataFolders"/>) &lt; real environment variables &lt; command
    /// line, so a server can still override any value with an environment variable. Returns the sets that were read: none when no environment is selected
    /// (non-development host without PEMS_ENV) and there is no data folder.</summary>
    public static IReadOnlyList<EnvFileSet> AddPemsEnvFiles(this ConfigurationManager configuration, string hostEnvironmentName, string contentRoot, string? name = null)
    {
        var sets = new List<EnvFileSet>();
        name ??= EnvFiles.ResolveName(Environment.GetEnvironmentVariable(EnvFiles.EnvNameVariable), hostEnvironmentName);
        if (name is not null)
            sets.Add(EnvFiles.Load(name, EnvFiles.FindDirectory(
                Environment.GetEnvironmentVariable(EnvFiles.DirectoryVariable), contentRoot, AppContext.BaseDirectory)
                ?? throw new DirectoryNotFoundException(
                    $"No '{EnvFiles.DirectoryName}' folder found for PEMS_ENV='{name}' (searched from '{contentRoot}'). " +
                    $"Set {EnvFiles.DirectoryVariable} or create env/{name}.env (see env/README.md).")));

        var data = configuration[DataFolders.Setting] is { Length: > 0 } given ? given : sets.FirstOrDefault()?.Values.GetValueOrDefault(DataFolders.Setting);
        var folders = new DataFolders(data);
        if (folders.Root is not null && EnvFiles.LoadFolders(folders.Settings!, folders.Secrets!) is { } own) sets.Add(own);
        if (sets.Count == 0) return sets;

        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in sets.SelectMany(s => s.Values)) values[key] = value;
        values[DataFolders.Setting] = folders.Root;   // a file of the data folder does not name another one

        // Insert before the environment-variable source so real environment variables keep the last word.
        var source = new Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource { InitialData = values };
        var index = configuration.Sources.ToList()
            .FindIndex(s => s.GetType().Name == "EnvironmentVariablesConfigurationSource");
        if (index < 0)
            configuration.Sources.Add(source);
        else
            configuration.Sources.Insert(index, source);

        return sets;
    }

    /// <summary>A setting that must be defined in the environment files (no silent in-code default).</summary>
    public static string Required(this IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"Missing required setting '{key}'. Define it in env/<name>.env (or env/<name>.secrets.env for secrets) " +
                $"or as the environment variable {key.Replace(":", "__")}.");
        return value;
    }

    public static int RequiredInt(this IConfiguration configuration, string key)
        => int.TryParse(configuration.Required(key), System.Globalization.NumberStyles.Integer,
               System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new InvalidOperationException($"Setting '{key}' must be an integer.");

    public static double RequiredDouble(this IConfiguration configuration, string key)
        => double.TryParse(configuration.Required(key), System.Globalization.NumberStyles.Float,
               System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new InvalidOperationException($"Setting '{key}' must be a number.");

    public static bool RequiredBool(this IConfiguration configuration, string key)
        => bool.TryParse(configuration.Required(key), out var v)
            ? v
            : throw new InvalidOperationException($"Setting '{key}' must be true or false.");
}
