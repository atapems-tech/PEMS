using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1086: the parts of the staged import for a file that only sets fields of records that already exist (existing mode "confirm": an assignment sheet). All of it is data of the import
// profile (the parameters of record.import.stage); no module, model, table or field name is known here.
//   existing: "confirm"                          a compared field (conflictOn, else the written ones) that is EMPTY on the record is filled like an update; one that holds another value needs the
//                                                reviewer's replace. A required field of the target that the file does not write is not asked for: the record has it. The commit looks at the
//                                                live record again, so a value set since the stage is not overwritten without the replace either.
//   lookups.<field>.agree: { rowField: other }   a cell of the row that must say the same as a field (model) or property (entity) of the row the lookup found; an empty cell or an empty value of
//                                                the found row is not compared. A difference makes the row invalid.
public static class StagedImportConfirm
{
    /// <summary>Whether the compared values of the record are all empty, so the changes fill it and need no confirmation.</summary>
    public static bool Fills(IEnumerable<string> changed, IReadOnlyDictionary<string, object?> record)
        => changed.All(f => StagedImportClassifier.Blank(record.GetValueOrDefault(f)));

    /// <summary>At the commit: a confirm-mode change that the live record no longer allows without the reviewer's replace (it got another value since the stage).</summary>
    public static bool Overtaken(JsonObject parameters, bool replace, IReadOnlyDictionary<string, object?> changes, IReadOnlyDictionary<string, object?> live)
        => !replace && Mode(parameters) == StagedImportClassifier.Modes.Confirm && !Fills(changes.Keys, live);

    private static string? Mode(JsonObject parameters)
        => parameters["existing"] is JsonObject o ? EntityJson.Str(o["mode"]) : EntityJson.Str(parameters["existing"]);

    /// <summary>The fields of the looked-up rows a lookup's <c>agree</c> compares.</summary>
    public static IReadOnlyList<string> AgreeNames(JsonObject lookup)
        => lookup["agree"] is JsonObject agree ? agree.Select(x => EntityJson.Str(x.Value)).OfType<string>().Distinct(StringComparer.Ordinal).ToList() : [];

    /// <summary>The texts of a looked-up row that <c>agree</c> compares, by field; null when the lookup has none.</summary>
    public static IReadOnlyDictionary<string, string>? AgreeValues(IReadOnlyList<string> names, IReadOnlyDictionary<string, object?> row)
        => names.Count == 0 ? null : names.ToDictionary(n => n, n => EntityJson.Show(row.GetValueOrDefault(n)), StringComparer.Ordinal);

    /// <summary>The cells of the row that say something else than the row the lookup <paramref name="field"/> found.</summary>
    public static IEnumerable<StagedImportClassifier.Message> Disagreements(string field, IReadOnlyDictionary<string, string> agree, StagedImportClassifier.LookupCandidate found,
        IReadOnlyDictionary<string, string?> cells)
    {
        foreach (var (cell, other) in agree)
        {
            var given = cells.GetValueOrDefault(cell);
            var held = found.Compared?.GetValueOrDefault(other);
            if (string.IsNullOrWhiteSpace(given) || string.IsNullOrWhiteSpace(held) || StagedImportClassifier.SameText(given, held)) continue;
            yield return new(field, "disagrees", StagedImportClassifier.Levels.Error, TranslatableText.Of(
                ("en", $"{cell}: the file says '{given.Trim()}', but {field} '{found.Code ?? found.Name}' has '{held.Trim()}'."),
                ("fa", $"{cell}: فایل «{given.Trim()}» دارد، ولی {field} «{found.Code ?? found.Name}» مقدار «{held.Trim()}» دارد.")));
        }
    }

    /// <summary>The problem of a lookup's <c>agree</c>, or null.</summary>
    public static string? Problem(JsonNode? agree)
        => agree is null || agree is JsonObject { Count: > 0 } o && o.All(x => EntityJson.Str(x.Value) is { Length: > 0 })
            ? null : "agree maps a cell of the row to the field of the looked-up row it must equal.";
}
