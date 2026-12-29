using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// values.ids (a step): one list of the ids of a model out of several posted ones and a typed or imported list of names, for the write steps after it (a link
// list of a model).

public sealed class ValuesIdsStep(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler,
    IStepResultKeys
{
    public const string HandlerKey = "values.ids";
    public const int MaxFrom = 10, MaxIds = 1000, MaxNames = 1000, Shown = 20, MaxFileBytes = 1024 * 1024;
    private const int Chunk = 500;
    private static TranslatableText Unknown => EngineText("engine.oneChosenItemsDoesNot");

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["ids", "count", "first", "names"];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        void Readable(string? label, string at)
        {
            if (!RecordLookups.IsLabel(label)) errors.UnknownField(at, "A field of the target, or a template of its fields, is expected.");
        }
        if (!IsModelName(parameters?["target"])) errors.Required("/target", "target is a model (module.model).");
        else Readable(Str(parameters?["targetLabel"]), "/targetLabel");
        if (EntityJson.Names(parameters?["from"]).Count is 0 or > MaxFrom) errors.Required("/from", $"from names 1 to {MaxFrom} values that hold ids.");
        if (parameters?["typed"] is { } typedNode)
        {
            if (typedNode is not JsonObject typed || Str(typed["file"]) is null || EntityJson.Names(typed["by"]).Count is 0 or > 5
                || typed["unmatched"] is null || CatalogInputs.Of("values.ids.typed").Unknown(typed).Any())
                errors.WrongType("/typed", "typed is { file, by: 1 to 5 properties or templates, unmatched: text }.");
            else
            {
                DataSourceDefinitionPart.CheckLabel(typed["unmatched"], "/typed/unmatched", errors);
                foreach (var form in EntityJson.Names(typed["by"])) Readable(form, "/typed/by");
            }
        }
        if (parameters?["except"] is { } left && EntityJson.Names(left).Count is 0 or > MaxFrom)
            errors.WrongType("/except", $"except names 1 to {MaxFrom} posted lists whose ids are left out.");
        if ((parameters?["notIn"] is null) != (parameters?["repeated"] is null) || parameters?["notIn"] is { } other
            && EntityJson.Names(other).Count is 0 or > MaxFrom)
            errors.WrongType("/notIn", "notIn names posted lists and comes with repeated, the text of the refusal.");
        if (parameters?["repeated"] is { } repeated) DataSourceDefinitionPart.CheckLabel(repeated, "/repeated", errors);
    }

    /// <summary>The ids of a posted text: whole numbers above zero, each once, in their order. Pure.</summary>
    public static IReadOnlyList<int> Ids(string? text)
        => (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => int.TryParse(FormEngine.NormalizeDigits(t), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0)
                .Distinct().ToList();

    /// <summary>The names of a typed list: one a line, also parted by semicolon, comma or tab, without quotes, each once in any case. Pure.</summary>
    public static IReadOnlyList<string> TypedNames(string text)
        => text.TrimStart('\uFEFF').Split(['\r', '\n', ';', ',', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().Trim('"').Trim())
            .Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The rows the names stand for: a name is the one row that has it in one of its forms; the others are answered as not matched. Pure.</summary>
    public static (IReadOnlyList<int> Ids, IReadOnlyList<string> Unmatched) Match(IReadOnlyList<string> names,
        IReadOnlyList<(int Id, IReadOnlyList<string?> Forms)> rows)
    {
        var byForm = rows.SelectMany(r => r.Forms.Select(f => f?.Trim()).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => (Form: f!, r.Id))).ToLookup(f => f.Form, f => f.Id, StringComparer.OrdinalIgnoreCase);
        var ids = new List<int>(); var unmatched = new List<string>();
        foreach (var name in names)
        {
            var hits = byForm[name].Distinct().ToList();
            if (hits.Count == 1) ids.Add(hits[0]); else unmatched.Add(name);
        }
        return (ids.Distinct().ToList(), unmatched);
    }

    private static ActionOutcome Refuse(JsonNode? message, IEnumerable<string> names, int count)
        => ActionOutcome.Refused(RefusalTexts.Fill(message?.Deserialize<TranslatableText>(PemsJson.Options)
            ?? Unknown, new Dictionary<string, object?>(StringComparer.Ordinal) { ["names"] = string.Join(", ", names.Take(Shown)), ["count"] = count }));

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (OwnErrors(p).Count > 0) return ActionOutcome.NotSetUp;
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var label = Str(p!["targetLabel"])!;
        if (await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(Str(p["target"]), ct) is not { } target)
            return ActionOutcome.Refused(Unknown);
        Task<List<Dictionary<string, object?>>> RowsAsync(IReadOnlyList<string> fields, string where, List<object?> values)
            => ActiveRowsAsync(db, target, fields, where, values, ct);
        var key = RecordSql.Column(target, "id");
        IEnumerable<int> Posted(string property) => EntityJson.Names(p![property]).SelectMany(f => Ids(invocation.Values.GetValueOrDefault(f)));
        var ids = Posted("from").Distinct().ToList();
        if (p["typed"] is JsonObject typed && (invocation.Files ?? []).FirstOrDefault(f => f.Field == Str(typed["file"]) && f.Length > 0) is { } file)
        {
            var (found, refused) = await TypedAsync(file, typed, RowsAsync, ct);
            if (refused is not null) return refused;
            ids = ids.Union(found).ToList();
        }
        var leftOut = Posted("except").ToHashSet();
        ids.RemoveAll(leftOut.Contains);
        var most = WholeNumber(p["max"]) ?? MaxIds;
        if (ids.Count > most)
            return ActionOutcome.Refused(EngineText("engine.atMostItemsCanChosen", most));

        var labels = new Dictionary<int, string?>();
        foreach (var part in ids.Chunk(Chunk))
            foreach (var row in await RowsAsync(RecordLookups.Names(label).ToList(), $" AND {key} IN ({RecordDb.Marks(part)})",
                part.Select(i => (object?)i).ToList()))
                labels[IdOf(row)] = Form(label, row)?.Trim();
        if (labels.Count != ids.Count) return ActionOutcome.Refused(Unknown);
        var twice = Posted("notIn").Where(labels.ContainsKey).Distinct().ToList();
        if (twice.Count > 0) return Refuse(p["repeated"], twice.Select(i => labels[i] ?? ""), twice.Count);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ids"] = string.Join(",", ids.Select(i => i.ToString(CultureInfo.InvariantCulture))), ["count"] = ids.Count.ToString(CultureInfo.InvariantCulture),
            ["first"] = ids.Count == 0 ? "" : ids[0].ToString(CultureInfo.InvariantCulture), ["names"] = string.Join(", ", ids.Select(i => labels[i])),
        });
    }

    // the active rows of the target under a condition: the id and the asked fields the target has
    private static Task<List<Dictionary<string, object?>>> ActiveRowsAsync(PEMSDbContext db, RecordModel target, IReadOnlyList<string> fields, string where,
        List<object?> values, CancellationToken ct)
    {
        var active = RecordFields.Of(target, "is-active") is null ? "1 = 1" : $"{RecordSql.Column(target, "is-active")} = 1";
        var columns = fields.Where(f => RecordFields.Of(target, f) is not null).Distinct(StringComparer.Ordinal).ToList();
        return RecordDb.RowsAsync(db,
            $"SELECT {RecordSql.Column(target, "id")}{string.Concat(columns.Select(c => ", " + RecordSql.Column(target, c)))} "
            + $"FROM {RecordSql.Quoted(target.Key)} WHERE {active}{where};", values, ["id", .. columns], ct);
    }

    // the text a row is known by: a field, or a template of them
    private static string? Form(string form, Dictionary<string, object?> row)
        => EntityLabel.IsTemplate(form) ? RecordLookups.Compose(form, n => row.GetValueOrDefault(n)) : EntityJson.Show(row.GetValueOrDefault(form));

    private static int IdOf(Dictionary<string, object?> row) => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

    // the ids of the rows the posted file names, one name a line
    private static async Task<(IEnumerable<int> Ids, ActionOutcome? Refused)> TypedAsync(UploadedFile file, JsonObject typed,
        Func<IReadOnlyList<string>, string, List<object?>, Task<List<Dictionary<string, object?>>>> read, CancellationToken ct)
    {
        if (file.Length > MaxFileBytes)
            return ([], ActionOutcome.Refused(file.Field,
                FileUploadAction.Reason(PEMS.Application.Uploads.UploadErrors.TooLarge, file.FileName, MaxFileBytes / (1024 * 1024))));
        string text;
        using (var reader = new StreamReader(file.Open(), Encoding.UTF8)) text = await reader.ReadToEndAsync(ct);
        var names = TypedNames(text).Take(MaxNames).ToList();
        var forms = EntityJson.Names(typed["by"]);
        var rows = await read(forms.SelectMany(RecordLookups.Names).ToList(), "", []);
        var (found, unmatched) = Match(names, rows.Select(r => (IdOf(r), (IReadOnlyList<string?>)forms.Select(f => Form(f, r)).ToList())).ToList());
        return (found, unmatched.Count > 0 ? Refuse(typed["unmatched"], unmatched, unmatched.Count) : null);
    }
}
