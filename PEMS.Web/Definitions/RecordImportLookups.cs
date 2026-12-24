using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1374: the lookup columns of record.import. A sheet names a row of a list by its code, its name or one of its aliases; the field keeps the id of that row:
//   "columns": ["asset", "kind", "-", "note"], "key": "asset", "existing": "fill",
//   "lookups": { "asset": { "name": "TagNumber" }, "department": { "code": "Code", "name": "Name", "aliases": "OtherNames" } }
// The list is the target of the lookup field, read as the staged import reads it (StagedImportStageAction.LookupsAsync). Only an exact match of one active row counts (without case and double spaces):
// a text that fits no row or several rows is a problem of its line, nothing is guessed. A lookup may be the key: the held row is then found by the id. "-" is a column that is not read.
public static class RecordImportLookups
{
    /// <summary>The name of a column of the sheet that is not read.</summary>
    public const string Unread = "-";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("record.import.lookup");

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public static void Check(JsonObject parameters, IReadOnlyCollection<string> columns, List<DefinitionFieldError> errors)
    {
        if (parameters["lookups"] is not { } node) return;
        if (node is not JsonObject lookups) { errors.Add(new("/lookups", "wrong-type", "Def_Err_Type", "lookups is an object: a column to { code, name, aliases }.")); return; }
        foreach (var (field, spec) in lookups)
        {
            var at = "/lookups/" + field;
            if (!columns.Contains(field)) errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", $"'{field}' is not a column of the sheet."));
            if (spec is not JsonObject inputs) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An object { code, name, aliases } is expected.")); continue; }
            foreach (var name in Inputs.Unknown(inputs)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here."));
        }
    }

    /// <summary>The rows each lookup column may name; empty without lookups.</summary>
    public static async Task<(IReadOnlyDictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>> Lists, TranslatableText? Refusal)> ReadAsync(
        IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var (lists, refusal) = await StagedImportStageAction.LookupsAsync(services, db, services.GetRequiredService<RecordTypeRegistry>(), type,
            new Dictionary<string, RecordType>(StringComparer.Ordinal), new JsonObject { ["lookups"] = parameters["lookups"]?.DeepClone() }, new Dictionary<string, object?>(StringComparer.Ordinal), roles, ct);
        return (lists ?? new(StringComparer.Ordinal), refusal);
    }

    /// <summary>The cells with the id in place of the text of each lookup column, or what is wrong with the line. An empty cell stays empty. Pure.</summary>
    public static (string[] Cells, TranslatableText? Problem) Resolve(IReadOnlyList<string> columns, string[] cells, IReadOnlyDictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>> lists)
    {
        if (lists.Count == 0) return (cells, null);
        var resolved = (string[])cells.Clone();
        for (var i = 0; i < columns.Count; i++)
        {
            if (cells[i].Length == 0 || !lists.TryGetValue(columns[i], out var list)) continue;
            var text = cells[i];
            var found = list.Where(c => c.Active && (StagedImportClassifier.SameText(c.Code, text) || StagedImportClassifier.SameText(c.Name, text) || c.Aliases?.Any(a => StagedImportClassifier.SameText(a, text)) == true)).Take(2).ToList();
            if (found.Count == 0) return (cells, Msg($"\"{text}\" was not found or is inactive", $"«{text}» یافت نشد یا غیرفعال است"));
            if (found.Count > 1) return (cells, Msg($"\"{text}\" fits several rows", $"«{text}» با چند ردیف جور است"));
            resolved[i] = found[0].Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return (resolved, null);
    }

    /// <summary>What "existing": "fill" writes: the values of the sheet for the fields of the held row that are empty. Pure.</summary>
    public static Dictionary<string, object?> Missing(IReadOnlyDictionary<string, object?> held, IReadOnlyDictionary<string, object?> wanted)
        => wanted.Where(w => !StagedImportClassifier.Blank(w.Value) && StagedImportClassifier.Blank(held.GetValueOrDefault(w.Key))).ToDictionary(w => w.Key, w => w.Value, StringComparer.Ordinal);
}
