using System.Reflection;

namespace PEMS.Shared.Configuration;

/// <summary>What the build wrote into a program (SCRUM-1579): the product version of <c>Directory.Build.props</c>, and for the web program the commit with its
/// date. It is read from the program itself, so a copy or an installed one says the same as the first. The one place that reads a version or a build
/// date.</summary>
public sealed record ProductBuild(Version Version, DateOnly? BuildDate, string? Commit)
{
    /// <summary>A version that is handed out (tools/release/Release.ps1): there the licence is always checked, whatever the settings say.</summary>
    public bool IsRelease { get; private init; }

    public static ProductBuild Of(Assembly program)
    {
        var written = program.GetCustomAttributes<AssemblyMetadataAttribute>().ToLookup(a => a.Key, a => a.Value);
        return new(new Version(program.GetName().Version!.ToString(3)),
            DateOnly.TryParseExact(written["BuildDate"].FirstOrDefault(), "yyyy-MM-dd", out var date) ? date : null,
            written["Commit"].FirstOrDefault() is { Length: > 0 } commit ? commit : null)
        { IsRelease = written["Release"].Contains("true") };
    }

    public override string ToString() => $"{Version} ({BuildDate:O}, {Commit ?? "no commit"})";
}
