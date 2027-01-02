using System.Text.Json;

namespace PemsVendorTool.Core;

/// <summary>A module a licence can name, as its shipped definition says in <c>license</c>.</summary>
public sealed record ModuleName(string Name, string Title)
{
    public static IReadOnlyList<ModuleName> All { get; } = Read();

    private static List<ModuleName> Read()
    {
        var program = typeof(ModuleName).Assembly;
        var found = new List<ModuleName>();
        foreach (var file in program.GetManifestResourceNames().Where(n => n.StartsWith("module.", StringComparison.Ordinal)))
        {
            using var stream = program.GetManifestResourceStream(file)!;
            using var definition = JsonDocument.Parse(stream);
            var root = definition.RootElement;
            if (root.TryGetProperty("payload", out var payload) && payload.TryGetProperty("module", out var module) && module.TryGetProperty("license", out var name))
                found.Add(new(name.GetString()!, root.GetProperty("title").GetProperty("en").GetString()!));
        }
        return found.OrderBy(m => m.Title, StringComparer.Ordinal).ToList();
    }
}
