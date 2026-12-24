using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1080: values.ids (a step): one list of the ids of an entity out of several posted ones and a typed or imported list of names, for the write steps after it (a link list of a model).
//   { "as": "to", "handler": "values.ids", "values": { "group": "step:group.employees" },
//     "parameters": { "target": "entity:Employee", "targetLabel": "{FirstName} {LastName}", "from": [ "toEmployeeIds", "group" ],
//       "typed": { "file": "recipientList", "by": [ "PersonnelCode", "Email", "{FirstName} {LastName}" ], "unmatched": { "fa": "...{count}...{names}", "en": "..." } },
//       "except": [ "ownerId" ], "notIn": [ "ccEmployeeIds" ], "repeated": { "fa": "...{names}", "en": "..." }, "max": 500 } }
// from: the values that hold ids ("3,7"), each id once, in that order. typed: a posted text file with one name a line (also ; , and tab part them); a name is a row when exactly one active row has it
// in one of the forms of by (any case); a name of none or of more refuses the action with unmatched ({count}, {names}: the first twenty). except: other posted lists whose ids are left out. notIn: other posted lists that may not hold one of the ids
// (repeated, {names}). Every id is an active row of the target. The step returns ids, count, first (the first id) and names (the labels, in order). It writes nothing and has no right of its own.

public sealed class ValuesIdsStep(IServiceScopeFactory scopes, EntityCatalog catalog) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "values.ids";
    public const int MaxFrom = 10, MaxIds = 1000, MaxNames = 1000, Shown = 20, MaxFileBytes = 1024 * 1024;
    private const int Chunk = 500;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:values.ids");
    private static readonly TranslatableText Unknown = TranslatableText.Of(("en", "One of the chosen items does not exist or is inactive."), ("fa", "یکی از موردهای انتخاب‌شده وجود ندارد یا غیرفعال است."));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["ids", "count", "first", "names"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of values.ids."));
        void Readable(string? label, string at)
        {
            if (label is null || !RecordLookups.IsLabel(label) || RecordEntityLookups.EntityName(EntityJson.Str(parameters?["target"])) is not { } name || RecordEntityLookups.Problem(catalog, name, label) is not null)
                errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", "A readable property of the target, or a template of them, is expected."));
        }
        if (RecordEntityLookups.EntityName(EntityJson.Str(parameters?["target"])) is null) errors.Add(new("/target", "required", "Def_Err_Required", "target is a platform entity (entity:Name)."));
        else Readable(EntityJson.Str(parameters?["targetLabel"]), "/targetLabel");
        if (EntityJson.Names(parameters?["from"]).Count is 0 or > MaxFrom) errors.Add(new("/from", "required", "Def_Err_Required", $"from names 1 to {MaxFrom} values that hold ids."));
        if (parameters?["typed"] is { } typedNode)
        {
            if (typedNode is not JsonObject typed || EntityJson.Str(typed["file"]) is null || EntityJson.Names(typed["by"]).Count is 0 or > 5 || typed["unmatched"] is null || typed.Any(t => t.Key is not ("file" or "by" or "unmatched")))
                errors.Add(new("/typed", "wrong-type", "Def_Err_Type", "typed is { file, by: 1 to 5 properties or templates, unmatched: text }."));
            else
            {
                DataSourceDefinitionKind.CheckLabel(typed["unmatched"], "/typed/unmatched", errors);
                foreach (var form in EntityJson.Names(typed["by"])) Readable(form, "/typed/by");
            }
        }
        if (parameters?["except"] is { } left && EntityJson.Names(left).Count is 0 or > MaxFrom) errors.Add(new("/except", "wrong-type", "Def_Err_Type", $"except names 1 to {MaxFrom} posted lists whose ids are left out."));
        if ((parameters?["notIn"] is null) != (parameters?["repeated"] is null) || parameters?["notIn"] is { } other && EntityJson.Names(other).Count is 0 or > MaxFrom)
            errors.Add(new("/notIn", "wrong-type", "Def_Err_Type", "notIn names posted lists and comes with repeated, the text of the refusal."));
        if (parameters?["repeated"] is { } repeated) DataSourceDefinitionKind.CheckLabel(repeated, "/repeated", errors);
        if (parameters?["max"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var most) && most is >= 1 and <= MaxIds)) errors.Add(new("/max", "range", "Def_Err_Range", $"max is a whole number from 1 to {MaxIds}."));
        return errors;
    }

    /// <summary>The ids of a posted text: whole numbers above zero, each once, in their order. Pure.</summary>
    public static IReadOnlyList<int> Ids(string? text)
        => (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => int.TryParse(FormEngine.NormalizeDigits(t), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();

    /// <summary>The names of a typed list: one a line, also parted by semicolon, comma or tab, without quotes, each once in any case. Pure.</summary>
    public static IReadOnlyList<string> TypedNames(string text)
        => text.TrimStart('\uFEFF').Split(['\r', '\n', ';', ',', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().Trim('"').Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The rows the names stand for: a name is the one row that has it in one of its forms; the others are answered as not matched. Pure.</summary>
    public static (IReadOnlyList<int> Ids, IReadOnlyList<string> Unmatched) Match(IReadOnlyList<string> names, IReadOnlyList<(int Id, IReadOnlyList<string?> Forms)> rows)
    {
        var byForm = rows.SelectMany(r => r.Forms.Select(f => f?.Trim()).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => (Form: f!, r.Id))).ToLookup(f => f.Form, f => f.Id, StringComparer.OrdinalIgnoreCase);
        var ids = new List<int>(); var unmatched = new List<string>();
        foreach (var name in names)
        {
            var hits = byForm[name].Distinct().ToList();
            if (hits.Count == 1) ids.Add(hits[0]); else unmatched.Add(name);
        }
        return (ids.Distinct().ToList(), unmatched);
    }

    private static ActionOutcome Refuse(JsonNode? message, IEnumerable<string> names, int count)
        => ActionOutcome.Refused(RecordWrites.Fill(message?.Deserialize<TranslatableText>(PemsJson.Options) ?? Unknown, new Dictionary<string, object?>(StringComparer.Ordinal) { ["names"] = string.Join(", ", names.Take(Shown)), ["count"] = count }));

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (ValidateParameters(p).Count > 0) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var name = RecordEntityLookups.EntityName(EntityJson.Str(p!["target"]))!;
        var entity = catalog.Get(name)!;
        var label = EntityJson.Str(p["targetLabel"])!;
        if (RecordRowAccess.EntityTable(db.Model, name) is not { } table || table.Columns.GetValueOrDefault(entity.KeyProperty) is not { } key) return ActionOutcome.Refused(Unknown);
        var active = table.Columns.GetValueOrDefault("IsActive") is { } flag ? $"{flag} = 1" : "1 = 1";

        async Task<List<Dictionary<string, object?>>> RowsAsync(IReadOnlyList<string> properties, string where, IReadOnlyList<object?> values)
        {
            var columns = properties.Where(table.Columns.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
            var rows = await RecordDb.RowsAsync(db, $"SELECT {key}{string.Concat(columns.Select(c => ", " + table.Columns[c]))} FROM {table.Table} WHERE {active}{where};", values.ToList(), ["id", .. columns], ct);
            return rows.Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        }
        static string? Form(string form, Dictionary<string, object?> row)
            => EntityLabel.IsTemplate(form) ? RecordLookups.Compose(form, n => row.GetValueOrDefault(n)) : EntityJson.Show(row.GetValueOrDefault(form));
        static int IdOf(Dictionary<string, object?> row) => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

        var ids = EntityJson.Names(p["from"]).SelectMany(f => Ids(invocation.Values.GetValueOrDefault(f))).Distinct().ToList();
        if (p["typed"] is JsonObject typed && (invocation.Files ?? []).FirstOrDefault(f => f.Field == EntityJson.Str(typed["file"]) && f.Length > 0) is { } file)
        {
            if (file.Length > MaxFileBytes) return ActionOutcome.Refused(file.Field, FileUploadAction.Reason(PEMS.Application.Uploads.UploadErrors.TooLarge, file.FileName, MaxFileBytes / (1024 * 1024)));
            string text;
            using (var reader = new StreamReader(file.Open(), Encoding.UTF8)) text = await reader.ReadToEndAsync(ct);
            var names = TypedNames(text).Take(MaxNames).ToList();
            var forms = EntityJson.Names(typed["by"]);
            var rows = await RowsAsync(forms.SelectMany(RecordLookups.Names).ToList(), "", []);
            var (found, unmatched) = Match(names, rows.Select(r => (IdOf(r), (IReadOnlyList<string?>)forms.Select(f => Form(f, r)).ToList())).ToList());
            if (unmatched.Count > 0) return Refuse(typed["unmatched"], unmatched, unmatched.Count);
            ids = ids.Concat(found).Distinct().ToList();
        }
        var leftOut = EntityJson.Names(p["except"]).SelectMany(f => Ids(invocation.Values.GetValueOrDefault(f))).ToHashSet();
        ids.RemoveAll(leftOut.Contains);
        var most = p["max"] is JsonValue mv && mv.TryGetValue<int>(out var max) ? max : MaxIds;
        if (ids.Count > most) return ActionOutcome.Refused(TranslatableText.Of(("en", $"At most {most} items can be chosen."), ("fa", $"حداکثر {most} مورد را می‌توان انتخاب کرد.")));

        var labels = new Dictionary<int, string?>();
        foreach (var part in ids.Chunk(Chunk))
            foreach (var row in await RowsAsync(RecordLookups.Names(label).ToList(), $" AND {key} IN ({string.Join(", ", part.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)))})", part.Select(i => (object?)i).ToList()))
                labels[IdOf(row)] = Form(label, row)?.Trim();
        if (labels.Count != ids.Count) return ActionOutcome.Refused(Unknown);
        var twice = EntityJson.Names(p["notIn"]).SelectMany(f => Ids(invocation.Values.GetValueOrDefault(f))).Where(labels.ContainsKey).Distinct().ToList();
        if (twice.Count > 0) return Refuse(p["repeated"], twice.Select(i => labels[i] ?? ""), twice.Count);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ids"] = string.Join(",", ids.Select(i => i.ToString(CultureInfo.InvariantCulture))), ["count"] = ids.Count.ToString(CultureInfo.InvariantCulture),
            ["first"] = ids.Count == 0 ? "" : ids[0].ToString(CultureInfo.InvariantCulture), ["names"] = string.Join(", ", ids.Select(i => labels[i])),
        });
    }
}
