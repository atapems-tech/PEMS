using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The parts of the staged import for a file that only sets fields of records that already exist (existing mode "confirm": an assignment sheet). All of it is
// data of the import profile (the parameters of record.import.stage); no module, model, table or field name is known here. existing.
public static class StagedImportConfirm
{
    /// <summary>Whether the compared values of the record are all empty, so the changes fill it and need no confirmation.</summary>
    public static bool Fills(IEnumerable<string> changed, IReadOnlyDictionary<string, object?> record)
        => changed.All(f => StagedImportClassifier.Blank(record.GetValueOrDefault(f)));

    /// <summary>At the commit: a confirm-mode change that the live record no longer allows without the reviewer's replace (it got another value since the
    /// stage).</summary>
    public static bool Overtaken(JsonObject parameters, bool replace, IReadOnlyDictionary<string, object?> changes, IReadOnlyDictionary<string, object?> live)
        => !replace && Mode(parameters) == StagedImportClassifier.Modes.Confirm && !Fills(changes.Keys, live);

    private static string? Mode(JsonObject parameters)
        => parameters["existing"] is JsonObject o ? Str(o["mode"]) : Str(parameters["existing"]);

    /// <summary>The fields of the looked-up rows a lookup's <c>agree</c> compares.</summary>
    public static IReadOnlyList<string> AgreeNames(JsonObject lookup)
        => lookup["agree"] is JsonObject agree ? agree.Select(x => Str(x.Value)).OfType<string>().Distinct(StringComparer.Ordinal).ToList() : [];

    /// <summary>The texts of a looked-up row that <c>agree</c> compares, by field; null when the lookup has none.</summary>
    public static IReadOnlyDictionary<string, string>? AgreeValues(IReadOnlyList<string> names, IReadOnlyDictionary<string, object?> row)
        => names.Count == 0 ? null : names.ToDictionary(n => n, n => EntityJson.Show(row.GetValueOrDefault(n)), StringComparer.Ordinal);

    /// <summary>The cells of the row that say something else than the row the lookup <paramref name="field"/> found.</summary>
    public static IEnumerable<StagedImportClassifier.Message> Disagreements(RecordModel target, string field, IReadOnlyDictionary<string, string> agree,
        StagedImportClassifier.LookupCandidate found,
        IReadOnlyDictionary<string, string?> cells)
    {
        foreach (var (cell, other) in agree)
        {
            var given = cells.GetValueOrDefault(cell);
            var held = found.Compared?.GetValueOrDefault(other);
            if (string.IsNullOrWhiteSpace(given) || string.IsNullOrWhiteSpace(held) || StagedImportClassifier.SameText(given, held)) continue;
            yield return new(field, "disagrees", StagedImportClassifier.Levels.Error,
                EngineText("stagedImport.fileSaysBut", RecordFields.Label(target, cell), given.Trim(), RecordFields.Label(target, field),
                    found.Code ?? found.Name, held.Trim()));
        }
    }

    public static string? Problem(JsonNode? agree)
        => agree is null || agree is JsonObject { Count: > 0 } o && o.All(x => Str(x.Value) is { Length: > 0 })
            ? null : "agree maps a cell of the row to the field of the looked-up row it must equal.";
}
