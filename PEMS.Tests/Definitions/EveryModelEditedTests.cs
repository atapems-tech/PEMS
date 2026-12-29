using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1420: every shipped model and flow is changed as an administrator changes it in the designers (a new field, a column, an option, another type, a next status), checked, published and read back.</summary>
[Collection(PublishedPieces.Name)]
public sealed class EveryModelEditedTests
{
    private const string User = "tester";
    private static readonly string[] Rules = ["access", "attachments", "conditions", "reminders", "rules"];
    private static readonly string[] Plain = ["number", "decimal", "date", "datetime"];
    private static readonly IDefinitionPart[] Kinds = BuildKinds();

    private static IDefinitionPart[] BuildKinds()
    {
        var registry = new PemsComponentRegistry();
        return ShippedKinds.Build(registry, new ComponentManifestCatalog(registry));
    }

    /// <summary>The counts are of the engine (FieldChangeSqlTests); here every published field has one row that fits.</summary>
    private sealed class OneRow : IFieldTypeChanges
    {
        public Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength, string? precision, string? scale, string? target)
            => Task.FromResult<List<FieldTypeChange>>([new("number", type, 1, 1, 0, [], false, [], null)]);
    }

    private sealed class Editor(DefinitionService definitions, string kind, string key, string reference)
    {
        private readonly DefinitionDesigner _designer = new(definitions, new OneRow());
        private readonly string _stored = $"core:{kind}:{key}{ServedDefinitions.StoredMark}";
        public List<string> Refused { get; } = [];
        public List<string> Done { get; } = [];
        private string Reference => reference;

        private async Task TryAsync(string what, Func<Task<(bool Success, string? Error)>> change)
        {
            var (success, error) = await change();
            if (success) Done.Add(what); else Refused.Add($"{kind} {key}, {what}: {error}");
        }

        public async Task<JsonObject> StoredAsync()
        {
            var row = (await ServedDefinitions.FindAsync(definitions, _stored))!.Row;
            return (await ServedDefinitions.CurrentAsync(definitions, new ServedDefinition(row, null)))!.Root!;   // with the lines its shared pieces write
        }

        /// <summary>Checked and published as the workbench does it; the other definitions it points to are not in this small world, so that check is left to the shipped package tests.</summary>
        public Task PublishAsync(string what) => TryAsync(what, async () =>
        {
            var id = (await ServedDefinitions.FindAsync(definitions, _stored))!.Row.Id;
            var draft = await definitions.GetDraftAsync(id);
            var valid = await definitions.ValidateAsync(id, draft.Value!.Info.Revision, User);
            var answer = valid.Success ? await definitions.PublishAsync(id, valid.Value!.Info.Revision, User) : null;
            return (answer?.Success == true, string.Join("; ", (valid.Errors ?? answer?.Errors)?.Select(e => $"{e.Pointer} {e.Message}") ?? [answer?.Code ?? ""]));
        });

        public async Task ModelAsync()
        {
            var before = await StoredAsync();
            var fields = before["fields"]!.AsArray().OfType<JsonObject>().ToList();
            await SavedAsTheyAreAsync(fields);
            await TryAsync("new field", () => _designer.SaveModelFieldAsync(Reference, new ModelFieldInput(null, "trial-word", "Trial word", "واژه آزمایشی", Type: "text", MaxLength: "50"), User));
            foreach (var (list, _) in (before["list"] as JsonObject ?? []).Where(l => (l.Value as JsonObject)?["columns"] is JsonArray))
            {
                var (added, error) = await _designer.AddLineAsync(_stored, $"/list/{list}/columns", "trial-word", User);
                if (error?.Contains("in a way of its own", StringComparison.Ordinal) != true) await TryAsync("column", () => Task.FromResult((added, error)));   // a report over several models
            }
            foreach (var (form, _) in (before["form"] as JsonObject ?? []).Where(f => (f.Value as JsonObject)?["fields"] is JsonArray))
            {
                var (added, error) = await _designer.AddLineAsync(_stored, $"/form/{form}/fields", "trial-word", User);
                if (error?.Contains("in a way of its own", StringComparison.Ordinal) != true) await TryAsync("form", () => Task.FromResult((added, error)));
            }
            if (fields.FirstOrDefault(f => f["choices"] is JsonArray) is { } choice)
                await TryAsync("option", () => SaveAgainAsync((string)choice["slug"]!, "\nTrial option | گزینه آزمایشی | trial-option" + ((string?)choice["type"] is "number" or "decimal" ? " | 987" : "")));
            if (FixedModels.Shipped.PlatformOf(key) is null && fields.FirstOrDefault(f => Plain.Contains((string?)f["type"]) && IsFree(before, f)) is { } plain)
                await TryAsync("type", () => _designer.SaveTypeChangeAsync(Reference, (string)plain["slug"]!, "text", "convert", User));
        }

        /// <summary>Saves a field with what its form shows, and more choices.</summary>
        private async Task<(bool Success, string? Error)> SaveAgainAsync(string slug, string moreChoices = "")
        {
            var v = (FieldItemValues)(await _designer.SlugItemAsync(Reference, "fields", slug)).Single();
            return await _designer.SaveModelFieldAsync(Reference, new ModelFieldInput(v.Self, v.Slug, v.TitleEn, v.TitleFa, Type: v.Type, MaxLength: v.MaxLength, Precision: v.Precision, Scale: v.Scale, Required: v.Required, DefaultValue: v.DefaultValue, Target: v.Target, Formula: v.Formula, ReadRoles: v.ReadRoles, WriteRoles: v.WriteRoles, HelpEn: v.HelpEn, HelpFa: v.HelpFa, Choices: v.Choices + moreChoices), User);
        }

        /// <summary>Opening a field and saving it as it is refuses nothing and changes nothing.</summary>
        private async Task SavedAsTheyAreAsync(IReadOnlyList<JsonObject> fields)
        {
            foreach (var slug in fields.Select(f => (string)f["slug"]!))
            {
                await TryAsync("field as it is", async () =>
                {
                    var (saved, error) = await SaveAgainAsync(slug);
                    return (saved, $"{slug}: {error}");
                });
            }
            var after = (await StoredAsync())["fields"]!.AsArray().OfType<JsonObject>().ToDictionary(f => (string)f["slug"]!);
            foreach (var f in fields.Where(f => !JsonNode.DeepEquals(f, after[(string)f["slug"]!])))
                Refused.Add($"{kind} {key}, changed by a save: {f["slug"]}: {f.ToJsonString()} -> {after[(string)f["slug"]!].ToJsonString()}");
        }

        /// <summary>What a form asks is saved: the action of each of its modes writes the new field, or is worked out of the fields the form shows.</summary>
        public async Task SavedByTheFormsAsync()
        {
            var made = DefinitionSections.Expand(kind, key, await StoredAsync()).Definitions.Where(d => d.Kind is "form" or "action")
                .Select(d => (d.Kind, d.Key, Payload: (JsonObject)JsonNode.Parse(d.PayloadJson)!)).ToList();
            foreach (var form in made.Where(d => d.Kind == "form" && d.Payload["fields"] is JsonArray asked && asked.Any(f => (string?)f!["name"] is "trial-word" or "trialWord")))
                foreach (var action in (form.Payload["modes"] as JsonObject ?? new JsonObject { ["own"] = form.Payload.DeepClone() }).Select(m => (string?)(m.Value as JsonObject)?["actionKey"]).OfType<string>())
                {
                    var written = made.FirstOrDefault(d => d.Kind == "action" && d.Key == action).Payload;
                    var parameters = written?["parameters"]?.ToJsonString() ?? "";
                    var saved = parameters.Contains("\"map\"", StringComparison.Ordinal) ? Regex.IsMatch(parameters, "\"(trial-word|trialWord)\":\"trial-word\"")
                        : (written is null || (string?)written["kind"] == ActionConventions.Kind) && ActionConventions.TryParse(action, out var _, out var _);
                    saved &= Regex.Matches(parameters, "\"model\":\"([^\"]+)\"[^{]*\"map\":\\{[^{}]*\"trial-word\"").All(m => m.Groups[1].Value.Replace('-', '.') == key.Replace('-', '.'));   // the record it writes has the field
                    if (saved) Done.Add("form saves"); else Refused.Add($"{kind} {key}, form {form.Key}: {action} does not save the new field: {parameters}");
                }
        }

        /// <summary>A list shows the new column under its title, and its rows give the value.</summary>
        public async Task ShownByTheListsAsync()
        {
            var stored = await StoredAsync();
            var made = DefinitionSections.Expand(kind, key, stored).Definitions.ToLookup(d => d.Pointer);
            foreach (var (list, entry) in (stored["list"] as JsonObject ?? []).Where(l => (l.Value as JsonObject)?["columns"] is JsonArray columns && columns.Any(c => DefinitionDesigner.NameOf(c) == "trial-word")))
            {
                var given = made[$"/list/{list}"].ToList();
                var shown = given.Single(d => d.Kind is "page" or "component" or DefinitionSections.Screen);
                var page = shown.PayloadJson;
                if (shown.Kind == DefinitionSections.Screen && JsonNode.Parse(page)!["page"] is null)   // it arranges the derived list, which heads its columns and reads its rows by the model
                {
                    if (JsonNode.Parse(page)!["fields"]!.AsArray().Any(f => (string?)f == "trial-word")) Done.Add("list shows"); else Refused.Add($"{kind} {key}, list {list} does not show the new column: {page}");
                    continue;
                }
                var rows = (entry!["rows"] as JsonObject)?["fields"] is JsonArray ? given.Where(d => d.Kind == "data-source").Any(d => d.PayloadJson.Contains("\"trial-word\"", StringComparison.Ordinal)) : true;
                if (rows && Regex.IsMatch(page, "\"key\":\"trial-word\",\"header\":\\{[^}]*\"Trial word\"")) Done.Add("list shows"); else Refused.Add($"{kind} {key}, list {list} does not show the new column: {page}");
            }
        }

        /// <summary>A plain field that nothing else in the model needs in its type.</summary>
        private static bool IsFree(JsonObject model, JsonObject field)
        {
            var rules = string.Concat(Rules.Select(part => (model[part] ?? model["storage"]?[part])?.ToJsonString()));
            return field.All(p => p.Key is "slug" or "type" or "title" or "help" or "required" or "precision" or "scale") && !rules.Contains((string)field["slug"]!, StringComparison.Ordinal);
        }

        public async Task FlowAsync()
        {
            var last = Slug.SlugsIn((await StoredAsync())["statuses"]).Last();
            await TryAsync("status", () => _designer.SaveNextStatusAsync(Reference, new NextStatusInput(After: last, TitleEn: "Trial status", TitleFa: "وضعیت آزمایشی", Final: "true", StepEn: "Trial step", StepFa: "گام آزمایشی"), User));
        }
    }

    private static async Task<List<string>> EditAsync(string kind, Func<Editor, Task> change, string added, Dictionary<string, int> done)
    {
        var refused = new List<string>();
        void Refuse(params IEnumerable<string> lines) { lock (refused) refused.AddRange(lines); }
        // each definition has a small world of its own, so two are changed at a time
        await Parallel.ForEachAsync(ShippedDefinitions.Keys(kind).Where(Batch.Takes).ToList(), new ParallelOptions { MaxDegreeOfParallelism = 2 }, async (key, _) =>
        {
            var db = new DefinitionTestWorld().NewContext();
            var store = new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions()));
            var service = new DefinitionService(db, Kinds, new DefinitionLimits(), store, null, null, ShippedPackageWorld.ModelChecks(store));
            var payload = (JsonObject)JsonNode.Parse(ShippedDefinitions.ContainerText(kind, key))!["payload"]!;   // as the file holds it, with its short entries
            if (DefinitionSections.Expand(kind, key, payload).Definitions.FirstOrDefault(d => d.Kind == kind) is not { } shown) return;   // it holds lists and actions only
            var made = await service.CreateAsync(new CreateDefinition(kind, key, "core", """{"en":"Trial","fa":"آزمایش"}""", null, payload.ToJsonString(), "shipped"), User);
            if (!made.Success) { Refuse($"{kind} {key}, stored: {string.Join("; ", made.Errors?.Select(e => $"{e.Pointer} {e.Message}") ?? [])}"); return; }
            var editor = new Editor(service, kind, key, $"core:{shown.Kind}:{shown.Key}");
            await editor.PublishAsync("published as shipped");
            await change(editor);
            await editor.PublishAsync("published");
            if (!(await editor.StoredAsync()).ToJsonString().Contains($"\"{added}\"", StringComparison.Ordinal)) Refuse($"{kind} {key}: '{added}' is not there after the publish.");
            if (kind == "model" && (await store.GetPublishedAsync(kind, key))?.PayloadJson.Contains($"\"{added}\"", StringComparison.Ordinal) == false) Refuse($"{kind} {key}: the users do not get '{added}'.");
            if (kind == "model") { await editor.SavedByTheFormsAsync(); await editor.ShownByTheListsAsync(); }
            Refuse(editor.Refused);
            lock (done) foreach (var what in editor.Done) done[what] = done.GetValueOrDefault(what) + 1;
        });
        refused.Sort(StringComparer.Ordinal);
        return refused;
    }

    [Fact]
    public async Task Every_model_takes_a_field_a_column_an_option_and_another_type()
    {
        var done = new Dictionary<string, int>();
        var refused = await EditAsync("model", e => e.ModelAsync(), "trial-word", done);
        Assert.True(refused.Count == 0, $"{string.Join(", ", done)}\n{refused.Count} refused\n{string.Join('\n', refused)}");
        Assert.True(!Batch.Whole || done["published"] > 390 && done["field as it is"] > 3500 && done["type"] > 100 && done["option"] > 90 && done["column"] > 70 && done["list shows"] == done["column"] && done["form saves"] > 140, string.Join(", ", done));   // it tried what it says
    }

    [Fact]
    public async Task Every_flow_takes_a_next_status()
    {
        var done = new Dictionary<string, int>();
        var refused = await EditAsync("flow", e => e.FlowAsync(), "trial-status", done);
        Assert.True(refused.Count == 0, $"{string.Join(", ", done)}\n{refused.Count} refused\n{string.Join('\n', refused)}");
    }
}
