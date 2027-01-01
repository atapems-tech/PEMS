using System.Text.Json.Nodes;
using PEMS.Application.Migration;
using PEMS.Licensing.Formats;

namespace PEMS.Application.Definitions;

/// <summary>The version of a module as its definition says it (section <c>release</c>, docs/guidelines/17): its number, the versions of the core it fits and
/// what a user notices in it, in both languages.</summary>
public sealed record ModuleRelease(string Version, CoreRange Fits, JsonNode? Changes)
{
    public const string Section = "release";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("module.release"), FitsInputs = CatalogInputs.Of("module.release.fits");

    /// <summary>The release of a module definition; null when it says none.</summary>
    public static ModuleRelease? Of(JsonObject? module)
        => module?[Section] is JsonObject release && Str(release["version"]) is { } version && Str(release["fits"]?["from"]) is { } from
            ? new(version, new(from, Str(release["fits"]?["to"])), release["changes"]) : null;

    /// <summary>What is not right in the section. A module without one has no version of its own.</summary>
    internal static IEnumerable<DefinitionFieldError> Problems(JsonNode? section)
    {
        const string at = "/" + Section;
        if (section is null) return [];
        if (section is not JsonObject release || release["fits"] is not JsonObject fits)
            return [new(at, "wrong-type", "Def_Err_Type", "release is an object with version, fits and changes.")];

        List<DefinitionFieldError> found = [.. Inputs.Refused(release, at), .. FitsInputs.Refused(fits, at + "/fits")];
        foreach (var (place, value) in new[] { ("/version", release["version"]), ("/fits/from", fits["from"]), ("/fits/to", fits["to"]) })
            if ((value is not null || place != "/fits/to") && !ProductListFile.IsVersion(Str(value)))
                found.Add(new(at + place, "pattern", "Def_Err_Pattern", "A version is three numbers with a dot between them, as 1.0.0."));
        if (Str(fits["from"]) is { } from && Str(fits["to"]) is { } to && MigrationPackage.CompareVersions(to, from) < 0)
            found.Add(new(at + "/fits/to", "range", "Def_Err_Range", "The last version of the product cannot be before the first one."));
        if (Word((release["changes"] as JsonObject)?["fa"]) is null || Word((release["changes"] as JsonObject)?["en"]) is null)
            found.Add(new(at + "/changes", "required", "Def_Err_Required", "changes says in fa and en what is new in this version."));
        return found;
    }
}
