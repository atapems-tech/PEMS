using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;

namespace PEMS.Web.Definitions;

/// <summary>The checks of a flow against the models it names.</summary>
public static partial class SlugWorkflowShape
{
    /// <summary>The start problem of each responsibility owner whose key is not a responsibility (<paramref name="known"/>: the keys of the
    /// WorkflowActorResponsibility rows).</summary>
    public static IReadOnlyList<DefinitionFieldError> UnknownResponsibilities(JsonObject root, IReadOnlySet<string> known)
    {
        var errors = new List<DefinitionFieldError>();
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (Str(owner["kind"]) == ResponsibilityKind && Str(owner["key"]) is { } key && !known.Contains(key))
                    errors.Add(new(at + "/key", "unknown-responsibility", "Def_Err_UnknownField", $"The responsibility '{key}' does not exist."));
        return errors;
    }

    private static IEnumerable<(JsonObject Effect, string At)> OfKind(JsonObject root, string kind)
        => (root["transitions"] as JsonArray ?? [])
            .SelectMany((t, ti) => ((t as JsonObject)?["effects"] as JsonArray ?? [])
            .Select((e, i) => (Effect: e as JsonObject, At: $"/transitions/{ti}/effects/{i}")))
            .Where(e => Str(e.Effect?["kind"]) == kind).Select(e => (e.Effect!, e.At));

    /// <summary>Clone-record against the models: <c>link</c> is a lookup of this model to itself, <c>set</c> names its fields (never the status), and each
    /// child's <c>parent</c> is a lookup of that model to this one (<paramref name="models"/>: the models by key; a child model not in it does not
    /// exist).</summary>
    public static IReadOnlyList<DefinitionFieldError> CloneAgainstModels(JsonObject root, RecordModel model, IReadOnlyDictionary<string, RecordModel> models)
    {
        var errors = new List<DefinitionFieldError>();
        var status = ModelFlow.StatusField(model)?.Name;
        foreach (var (effect, at) in OfKind(root, "clone-record"))
        {
            if (Str(effect["link"]) is { } link && !(model.Field(link) is { Type: "lookup" } self && self.Target == model.Key))
                errors.Add(new(at + "/link", "not-self-lookup", "Def_Err_UnknownField", "link is a lookup of this model to itself."));
            foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                if (slug == status || model.Field(slug) is null)
                    errors.UnknownField($"{at}/set/{slug}", "set names a field of this model that is not its status.");
            foreach (var (slug, _) in effect["counted"] as JsonObject ?? [])
                if (model.Field(slug) is not { Type: "text" }) errors.UnknownField($"{at}/counted/{slug}", "counted names a text field of this model.");
            var children = effect["children"] as JsonArray ?? [];
            for (var c = 0; c < children.Count; c++)
                if (children[c] is JsonObject child && Str(child["model"]) is { } key
                    && (!models.TryGetValue(key, out var childModel) || childModel.Field(Str(child["parent"]) ?? "") is not { Type: "lookup" } parent
                        || parent.Target != model.Key))
                    errors.UnknownField($"{at}/children/{c}", $"{key} is a model with a lookup to this model named parent.");
                else if (children[c] is JsonObject skipped && Str(skipped["model"]) is { } skippedKey && models.TryGetValue(skippedKey, out var skippedModel))
                    foreach (var name in skipped["skip"] as JsonArray ?? [])
                        if (skippedModel.Field(Str(name) ?? "") is null)
                            errors.UnknownField($"{at}/children/{c}/skip", $"'{Str(name)}' is not a field of {skippedKey}.");
        }
        return errors;
    }

    /// <summary>Update-records against the models (<paramref name="models"/>, as they will be published).</summary>
    public static IReadOnlyList<DefinitionFieldError> UpdateRecordsAgainstModels(JsonObject root, RecordModel source,
        IReadOnlyDictionary<string, RecordModel> models)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "update-records"))
        {
            if (Str(effect["model"]) is not { } key) continue;
            if (!models.TryGetValue(key, out var target))
                { errors.Add(new(at + "/model", "unknown-model", "Def_Err_UnknownField", $"The model {key} does not exist.")); continue; }
            var status = ModelFlow.StatusField(target)?.Name;
            foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                if (slug == status)
                    errors.Add(new($"{at}/set/{slug}", "status-field", "Def_Err_Type",
                        "set never names the status; a status changes through the step of its own workflow (transition)."));
                else if (target.Field(slug) is null) errors.UnknownField($"{at}/set/{slug}", $"'{slug}' is not a field of {key}.");
            foreach (var (theirs, mine) in effect["match"] as JsonObject ?? [])
                if (RecordFields.Of(target, theirs) is null
                    || (Str(mine)?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) != true && RecordFields.Of(source, Str(mine)) is null))
                    errors.UnknownField($"{at}/match/{theirs}", $"match names a field of {key} and a field of this model.");
        }
        return errors;
    }

    /// <summary>Set-field against the model of the flow: <c>field</c> is a field of it that an effect may write (not its status, not a rollup) and a fixed
    /// <c>value</c> fits it. A step with such an effect is refused when it runs, so it is told before the flow is published.</summary>
    public static IReadOnlyList<DefinitionFieldError> SetFieldsAgainstModel(JsonObject root, RecordModel model)
    {
        var errors = new List<DefinitionFieldError>();
        var status = ModelFlow.StatusField(model)?.Name;
        foreach (var (effect, at) in OfKind(root, "set-field"))
        {
            if (Str(effect["field"]) is not { } slug) continue;   // told by the shape
            if (model.Field(slug) is not { } field) errors.UnknownField(at + "/field", $"'{slug}' is not a field of the model {model.Key}.");
            else if (slug == status)
                errors.Add(new(at + "/field", "status-field", "Def_Err_Type", "set-field never names the status; the step itself changes it."));
            else if (field.Rollup is not null)
                errors.Add(new(at + "/field", "computed-field", "Def_Err_Type", $"'{slug}' is worked out from other records, no effect writes it."));
            else if (Str(effect["value"]) is { } value && ModelFlows.IsFixed(value, field, out var worked) && worked is EntityJson.NotConvertible)
                errors.Add(new(at + "/value", "wrong-value", "Def_Err_Type", $"The value does not fit the field '{slug}' ({field.Type})."));
        }
        return errors;
    }

    /// <summary>Create-record against the models (<paramref name="models"/>, as they will be published).</summary>
    public static IReadOnlyList<DefinitionFieldError> CreateRecordsAgainstModels(JsonObject root, RecordModel source,
        IReadOnlyDictionary<string, RecordModel> models)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "create-record"))
        {
            if (Str((effect["each"] as JsonObject)?["model"]) is { } each && !models.ContainsKey(each))
                errors.Add(new(at + "/each/model", "unknown-model", "Def_Err_UnknownField", $"The model {each} does not exist."));
            if (Str(effect["model"]) is not { } key) continue;
            if (!models.TryGetValue(key, out var target))
                errors.Add(new(at + "/model", "unknown-model", "Def_Err_UnknownField", $"The model {key} does not exist."));
            else if (Str(effect["field"]) is { } link
                && (target.Field(link) is not { Type: "lookup" } back || (back.Target != source.Key && RecordSql.IsModelKey(back.Target, out _, out _)
                    && !StandsOn(source, models.GetValueOrDefault(back.Target)))))
                errors.Add(new(at + "/field", "not-a-link", "Def_Err_UnknownField",
                    $"field is a lookup of {key} to {source.Key}: the new record keeps this one there."));
            else if (Unfilled(source, target, effect) is { Count: > 0 } empty)
                errors.Add(DefinitionFieldError.Told(at + "/values", "required", "Def_Err_Required", (Needs(false, key, empty), Needs(true, key, empty))));
        }
        return errors;
    }

    private static string Needs(bool persian, string model, IEnumerable<RecordField> empty) => EngineWords.Say(persian, "workflow.newRecordNeeds", model,
        string.Join(EngineWords.Say(persian, "list.comma"), empty.Select(f => f.Named(persian ? "fa" : "en"))));

    // the required fields of the new record that neither the effect nor the engine fills, so every step with this effect would be refused
    private static List<RecordField> Unfilled(RecordModel source, RecordModel target, JsonObject effect)
    {
        var back = Str(effect["field"]) ?? target.Fields.FirstOrDefault(f => f.Type == "lookup" && f.Target == source.Key)?.Name;
        return target.Fields.Where(f => f is { Required: true, Default: null, Compute: null, Rollup: null, Numbering: null, NumberingCases: null, Scheme: null,
                NextScope: null, Rank: null } && f.Type != "status" && f.Name != back && (effect["values"] as JsonObject)?.ContainsKey(f.Name) != true
                && !ModelAdoptions.Waits(target, f.Name)).ToList();
    }

    /// <summary>True when the rows of <paramref name="type"/> are rows of <paramref name="other"/> too: its table stands on the table of the other under the
    /// same id, so a lookup to the other may keep it.</summary>
    private static bool StandsOn(RecordModel type, RecordModel? other)
        => type.Adopt?.Store?.Base is { } under && other?.Adopt?.Store is { } table
            && (under.Schema, under.Name, under.Key) == (table.Schema, table.Name, table.Key);

    /// <summary>The <c>values</c> of each create-record effect name fields of its target model (<paramref name="targets"/>: the models by key, as they will be
    /// published; a target not in it is not checked here).</summary>
    public static IReadOnlyList<DefinitionFieldError> ValuesAgainstTargets(JsonObject root, IReadOnlyDictionary<string, RecordModel> targets)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "create-record"))
            if (effect["values"] is JsonObject values && Str(effect["model"]) is { } key && targets.TryGetValue(key, out var target))
                foreach (var (slug, _) in values.Where(v => target.Field(v.Key) is null))
                    errors.UnknownField($"{at}/values/{slug}", $"'{slug}' is not a field of {key}.");
        return errors;
    }

    /// <summary>The checks of a model flow against its model, which <see cref="Validate"/> cannot make without it (run by <see cref="ModelFlowKeyedCheck"/>): a
    /// record-field owner names a <c>user</c> field of the model; B5.</summary>
    public static IReadOnlyList<DefinitionFieldError> AgainstModel(JsonObject root, RecordModel model)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            if (transitions[t] is not JsonObject transition || transition["guards"] is not { } guards) continue;
            var found = new List<DefinitionFieldError>();
            RecordRules.Validate(guards, model, found);
            // a guard is always asked, so it belongs to no rule set
            for (var g = 0; g < ((guards as JsonArray)?.Count ?? 0); g++)
                if (guards[g] is JsonObject guard && guard[RecordRules.SetProperty] is not null)
                    found.Add(new($"/rules/{g}/{RecordRules.SetProperty}", "not-allowed", "Def_Err_Type", "A guard of a step belongs to no rule set."));
            errors.AddRange(found.Select(e => e with { Pointer = Rebased(e.Pointer, t) }));
        }
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)   // a gate of a step is a gate of the model
            if (transitions[t] is JsonObject gated && Str(gated["gate"]) is { } gateName && model.Gates?.Gates.ContainsKey(gateName) != true)
                errors.Add(new($"/transitions/{t}/gate", "unknown-gate", "Def_Err_UnknownField", $"'{gateName}' is not a gate of the model {model.Key}."));
        for (var i = 0; i < statuses.Count; i++)   // the list field of each-participants is a field of the model
            if ((statuses[i] as JsonObject)?["vote"]?["participants"]?["each"] is { } eachNode && Str(eachNode) is { } eachField
                && model.Field(eachField) is null)
                errors.UnknownField($"/statuses/{i}/vote/participants/each", $"'{eachField}' is not a field of the model {model.Key}.");
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (Str(owner["kind"]) == ShippedResponsible.RecordField && Str(owner["field"]) is { } field && model.Field(field) is not { Type: "user" })
                    errors.UnknownField(at + "/field", $"'{field}' is not a user field of the model {model.Key}.");
        return errors;
    }

    /// <summary>A pointer of <see cref="RecordRules.Validate"/> on transition <paramref name="t"/>: <c>/rules</c> becomes
    /// <c>/transitions/t/guards</c>.</summary>
    public static string Rebased(string pointer, int t)
        => pointer.StartsWith("/rules", StringComparison.Ordinal) ? $"/transitions/{t}/guards" + pointer["/rules".Length..] : pointer;

    /// <summary>The start check of each transition's guards, <see cref="RecordRules.Problems"/> over the model with the guards as its rules (a count, settings
    /// or lookup naming a model or a field that does not exist), each prefixed with the transition's slug.</summary>
    public static IEnumerable<(int Transition, string Problem)> GuardProblems(ModelFlow flow, RecordModel model, IReadOnlyDictionary<string, RecordModel> types)
    {
        for (var t = 0; t < flow.Transitions.Count; t++)
            if (flow.Transitions[t].Guards is { Count: > 0 } guards)
                foreach (var problem in RecordRules.Problems(model with { Rules = guards }, types)
                    .Where(p => !p.Contains("of the computed field", StringComparison.Ordinal)))
                    yield return (t, $"transition {flow.Transitions[t].Slug}: {problem}");
    }

    /// <summary>The owner entries of one status with their pointers: the one object, or each entry of a list.</summary>
    internal static IEnumerable<(JsonObject Owner, string At)> Owners(JsonObject? status, string at) => status?["responsible"] switch
    {
        JsonObject one => [(one, at)],
        JsonArray list => list.Select((e, j) => (e as JsonObject, $"{at}/{j}")).Where(e => e.Item1 is not null).Select(e => (e.Item1!, e.Item2)),
        _ => [],
    };
}

/// <summary>The keyed check of a model flow (kind workflow, key <c>m.x</c>).</summary>
public sealed class ModelFlowKeyedCheck(PEMSDbContext db, IServiceProvider services) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Flow;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (root is null || !SlugWorkflowShape.IsSlugShape(root) || !RecordSql.IsModelKey(key, out _, out _)) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        // a flow beside a record is checked against that record's type, and the flow of a model against the type that names it
        var registry = services.GetRequiredService<RecordModelRegistry>();
        if ((await ModelAsync(app, Str(root["of"]) ?? key, ct) ?? await FlowPlace.TypeAsync(registry, key, payloadJson, ct)) is not { } model) return [];
        var errors = SlugWorkflowShape.AgainstModel(root, model).ToList();
        // a flow beside a record keeps its own
        if (root["of"] is null && ModelFlow.StatusField(model) is null)
            errors.Add(new("/statuses", "no-status-field", "Def_Err_UnknownField",
                $"The model {model.Key} has no field of the type status to keep the status in."));
        var targets = await TargetsAsync(app, root, model, ct);
        IEnumerable<DefinitionFieldError> Effects(JsonObject of) =>
        [
            .. SlugWorkflowShape.SetFieldsAgainstModel(of, model), .. SlugWorkflowShape.CreateRecordsAgainstModels(of, model, targets),
            .. SlugWorkflowShape.ValuesAgainstTargets(of, targets), .. SlugWorkflowShape.UpdateRecordsAgainstModels(of, model, targets),
        ];
        errors.AddRange(Effects(root));
        errors.AddRange(SlugWorkflowShape.OfEnter(root, Effects));
        errors.AddRange(SlugWorkflowShape.CloneAgainstModels(root, model, targets));
        // a responsibility owner names a responsibility row
        var keys = (root["statuses"] as JsonArray ?? []).SelectMany(s => SlugWorkflowShape.Owners(s as JsonObject, "")).Select(o => o.Owner)
            .Where(o => Str(o["kind"]) == SlugWorkflowShape.ResponsibilityKind).Select(o => Str(o["key"])).OfType<string>().Distinct(StringComparer.Ordinal)
                .ToList();
        if (keys.Count > 0)
        {
            var known = await db.WorkflowActorResponsibilities.AsNoTracking().Where(r => keys.Contains(r.ResponsibilityKey)).Select(r => r.ResponsibilityKey)
                .ToListAsync(ct);
            errors.AddRange(SlugWorkflowShape.UnknownResponsibilities(root, known.ToHashSet(StringComparer.Ordinal)));
        }
        if (ModelFlow.Parse(key, payloadJson) is { } flow && flow.Transitions.Any(t => t.Guards.Count > 0))
            foreach (var (index, problem) in SlugWorkflowShape.GuardProblems(flow, model, await GuardTypesAsync(app, flow, model, ct)))
                errors.Add(new($"/transitions/{index}/guards", "start-problem", "Def_Err_UnknownField", problem));
        return errors;
    }

    private async Task<Dictionary<string, RecordModel>> TargetsAsync(string app, JsonObject root, RecordModel model, CancellationToken ct)
    {
        var targets = new Dictionary<string, RecordModel>(StringComparer.Ordinal);
        var effects = SlugWorkflowShape.EffectsOf(root).ToList();
        foreach (var target in effects.Where(e => Str(e["kind"]) is "create-record" or "update-records")
                     // the children of a clone
                     .Concat(effects.SelectMany(e => (e["children"] as JsonArray ?? []).Append(e["each"]).OfType<JsonObject>())).Select(e => Str(e["model"]))
                     .OfType<string>().Distinct(StringComparer.Ordinal))
            if ((target == model.Key ? model : await ModelAsync(app, target, ct)) is { } found) targets[target] = found;
        // the models the new records are linked to
        foreach (var linked in effects.Where(e => Str(e["kind"]) == "create-record")
                     .Select(e => targets.GetValueOrDefault(Str(e["model"]) ?? "")?.Field(Str(e["field"]) ?? "")?.Target).OfType<string>().Distinct().ToList())
            if (!targets.ContainsKey(linked) && await ModelAsync(app, linked, ct) is { } type) targets[linked] = type;
        return targets;
    }

    private async Task<Dictionary<string, RecordModel>> GuardTypesAsync(string app, ModelFlow flow, RecordModel model, CancellationToken ct)
    {
        var types = new Dictionary<string, RecordModel>(StringComparer.Ordinal) { [model.Key] = model };
        var named = flow.Transitions.SelectMany(t => t.Guards)
            .SelectMany(g => g.Counts.Select(c => c.RecordModel).Append(g.Settings ?? "")
            .Concat(g.Lookups.Values.Select(f => model.Field(f)?.Target ?? "")));
        foreach (var other in named.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Where(n => !types.ContainsKey(n)))
            if (((RecordSql.IsModelKey(other, out _, out _) ? await ModelAsync(app, other, ct) : null)
                ?? await services.GetRequiredService<RecordModelRegistry>().GetAsync(other, ct)) is { } found)
                types[other] = found;
        return types;
    }

    /// <summary>The model <paramref name="key"/> (<c>m.x</c>) as it will be published: its open draft, else its published version; null when there is
    /// none.</summary>
    public async Task<RecordModel?> ModelAsync(string appKey, string key, CancellationToken ct)
    {
        if (!RecordSql.IsModelKey(key, out var module, out var model)) return null;
        var found = await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == SlugKinds.Model && d.Key == key && d.AppKey == appKey)
            .Select(d => new
            {
                Draft = d.Versions.Where(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated).Select(v => v.PayloadJson)
                    .FirstOrDefault(),
                Published = d.PublishedVersion != null ? d.PublishedVersion.PayloadJson : null,
            })
            .FirstOrDefaultAsync(ct);
        return (found?.Draft ?? found?.Published) is { } stored && DefinitionSections.HeadOf(SlugKinds.Model, key, stored) is { } payload
            ? ModelRecords.Parse(module, model, payload) : null;
    }
}
