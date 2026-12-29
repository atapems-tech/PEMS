using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary><c>Designer.TypeChange</c>; see <see cref="IFieldTypeChanges"/>.</summary>
public sealed class FieldTypeChanges(IServiceProvider services, PEMSDbContext db, IDefinitionService definitions, IDefinitionStore store,
    IDefinitionImpact impact, ICurrentUserService user) : IFieldTypeChanges
{
    private const int MostSamples = 10, MostPlaces = 50;
    private static readonly string[] Languages = ["en", "fa"];

    public async Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength = null, string? precision = null,
        string? scale = null, string? target = null)
    {
        if (!ModelDefinitionKind.Types.Contains(type) || await ServedDefinitions.FindAsync(definitions, reference) is not { } served
            || served.Summary.Kind != SlugKinds.Model) return [];
        var key = served.Summary.Key;
        if (!RecordSql.IsModelKey(key, out var module, out var model) || await store.GetPublishedAsync(SlugKinds.Model, key) is not { } published) return [];
        if (JsonNode.Parse(published.PayloadJson) is not JsonObject now || Field(now, field) is not { } was) return [];
        var from = Str(was["type"]) ?? "text";

        var next = (JsonObject)now.DeepClone();
        var changed = Field(next, field)!;
        DefinitionDesigner.DeclareChange(next, now, field, FieldChange.ConvertValues);
        foreach (var (name, value) in new (string, JsonNode?)[] { ("type", type), ("maxLength", Number(maxLength)), ("precision", Number(precision)),
            ("scale", Number(scale)), ("target", string.IsNullOrWhiteSpace(target) ? null : target) })
            if (value is null) changed.Remove(name); else changed[name] = value;
        if (await ServedDefinitions.CurrentAsync(definitions, served) is (_, _, var current, _) && ServedDefinitions.Parse(current) is { } draft
            && Field(draft, field)?["choices"] is { } choices) changed["choices"] = choices.DeepClone();

        // the whole container: the lists and forms beside the head name the field too
        var whole = ServedDefinitions.Parse((await ServedDefinitions.CurrentAsync(definitions, new ServedDefinition(served.Row, null)))?.OwnJson) ?? now;
        var answer = new FieldTypeChange(from, type, 0, 0, 0, [], !await SeesEveryValueAsync(key, field), await PlacesAsync(key, whole, field), null);
        try { return [await CountedAsync(ModelTable.Parse(module, model, next), field, answer)]; }
        catch (DbException fault)
        {
            SideWork.Failed(services.GetService<ILoggerFactory>(), fault, "The count of a type change");
            return [answer with { Problem = EngineText("designer.valuesNotCounted").Resolve(CultureInfo.CurrentUICulture) }];
        }
    }

    private async Task<bool> SeesEveryValueAsync(string key, string field)
        => await new RecordModelRegistry(store).GetAsync(key, CancellationToken.None) is { } records && records.Field(field) is { ReadRoles: null }
            && await RecordAccess.CanReadAsync(services, records, user.Roles, CancellationToken.None)
            && RecordRowAccess.Condition(await RecordRowAccess.BindAsync(services, records, user.Roles, CancellationToken.None), user.Roles, null,
                _ => "@none") is null;

    private async Task<FieldTypeChange> CountedAsync(ModelTable parsed, string field, FieldTypeChange answer)
    {
        if (!db.Database.IsSqlServer()) return answer;
        var table = await ModelSchemaApplier.PlacedAsync(services, db, parsed with { Fields = parsed.Fields.Where(f => f.Slug == field).ToList() },
            CancellationToken.None);
        if (table.Fields is not [var changed] || await ModelSchemaApplier.ReadAsync(db, table, CancellationToken.None) is not { } existing) return answer;
        var problem = FieldRetype.Plan(table, existing, changed)?.FirstOrDefault(c => c.Refusal is not null)?.Refusal
            ?? (table.Adopted && !await ModelSchemaApplier.MayAlterAsync(db, table.Table, CancellationToken.None) ? ModelSql.NoAlterRight(table.Table) : null);
        if (FieldRetype.Values(table, existing, changed) is not { } values) return answer with { Problem = problem };
        var counts = (await RecordDb.RowsAsync(db, values.Counts, [], ["rows", "fitting", "left"], CancellationToken.None))[0];
        int Count(string name) => Convert.ToInt32(counts[name], CultureInfo.InvariantCulture);
        var samples = answer.SamplesHidden || Count("left") == 0 ? []
            : (await RecordDb.RowsAsync(db, values.Samples(MostSamples), [], ["value"], CancellationToken.None)).Select(r => (string)r["value"]!).ToList();
        return answer with { Rows = Count("rows"), Fitting = Count("fitting"), NotFitting = Count("left"), Samples = samples, Problem = problem };
    }

    private async Task<IReadOnlyList<string>> PlacesAsync(string key, JsonObject model, string field)
    {
        var places = new List<string>();
        var word = new Regex($@"(?<![\w-]){Regex.Escape(field)}(?![\w-])", RegexOptions.CultureInvariant);
        Named(model, "", $"{SlugKinds.Model} {key} ", $"/fields/{(model["fields"] as JsonArray)!.IndexOf(Field(model, field))}");
        foreach (var by in (await impact.UsedByAsync(SlugKinds.Model, key)).DistinctBy(u => (u.Kind, u.Key))
            .Where(u => (u.Kind, u.Key) != (SlugKinds.Model, key)))
            if (places.Count < MostPlaces && await store.GetPublishedAsync(by.Kind, by.Key) is { } other)
                Named(JsonNode.Parse(other.PayloadJson), "", $"{by.Kind} {by.Key} ", null);
        return places.Take(MostPlaces).ToList();

        void Named(JsonNode? node, string at, string where, string? itself)
        {
            if (at == itself) return;
            if (Str(node) is { } text && word.IsMatch(text)) places.Add(where + at);
            for (var i = 0; node is JsonArray list && i < list.Count; i++) Named(list[i], $"{at}/{i}", where, itself);
            foreach (var (name, value) in (node as JsonObject ?? []).ExceptBy(Languages, p => p.Key))
                if (name == field) places.Add($"{where}{at}/{name}"); else Named(value, $"{at}/{name}", where, itself);
        }
    }

    private static JsonObject? Field(JsonObject model, string slug) => Objects(model["fields"]).FirstOrDefault(f => Str(f["slug"]) == slug);

    private static JsonNode? Number(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
