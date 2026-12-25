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
    /// <summary>
    /// SCRUM-1304 (E1-B10): the start problem of each responsibility owner whose key is not a responsibility (<paramref name="known"/>: the keys of the WorkflowActorResponsibility rows).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UnknownResponsibilities(JsonObject root, IReadOnlySet<string> known)
    {
        var errors = new List<DefinitionFieldError>();
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (KindChecks.Str(owner["kind"]) == ResponsibilityKind && KindChecks.Str(owner["key"]) is { } key && !known.Contains(key))
                    errors.Add(new(at + "/key", "unknown-responsibility", "Def_Err_UnknownField", $"The responsibility '{key}' does not exist."));
        return errors;
    }

    /// <summary>The effects of one kind in the transitions, with their pointers.</summary>
    private static IEnumerable<(JsonObject Effect, string At)> OfKind(JsonObject root, string kind)
        => (root["transitions"] as JsonArray ?? []).SelectMany((t, ti) => ((t as JsonObject)?["effects"] as JsonArray ?? []).Select((e, i) => (Effect: e as JsonObject, At: $"/transitions/{ti}/effects/{i}")))
            .Where(e => KindChecks.Str(e.Effect?["kind"]) == kind).Select(e => (e.Effect!, e.At));

    /// <summary>
    /// SCRUM-1304 (E1-B9): clone-record against the models: <c>link</c> is a lookup of this model to itself, <c>set</c> names its fields (never the status), and each child's <c>parent</c> is a
    /// lookup of that model to this one (<paramref name="models"/>: the models by key; a child model not in it does not exist).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> CloneAgainstModels(JsonObject root, RecordType model, IReadOnlyDictionary<string, RecordType> models)
    {
        var errors = new List<DefinitionFieldError>();
        var status = ModelFlow.StatusField(model)?.Name;
        foreach (var (effect, at) in OfKind(root, "clone-record"))
        {
            if (KindChecks.Str(effect["link"]) is { } link && !(model.Field(link) is { Type: "lookup" } self && self.Target == model.Key))
                errors.Add(new(at + "/link", "not-self-lookup", "Def_Err_UnknownField", "link is a lookup of this model to itself."));
            foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                if (slug == status || model.Field(slug) is null) errors.Add(new($"{at}/set/{slug}", "unknown-field", "Def_Err_UnknownField", "set names a field of this model that is not its status."));
            var children = effect["children"] as JsonArray ?? [];
            for (var c = 0; c < children.Count; c++)
                if (children[c] is JsonObject child && KindChecks.Str(child["model"]) is { } key
                    && (!models.TryGetValue(key, out var childModel) || childModel.Field(KindChecks.Str(child["parent"]) ?? "") is not { Type: "lookup" } parent || parent.Target != model.Key))
                    errors.Add(new($"{at}/children/{c}", "unknown-field", "Def_Err_UnknownField", $"{key} is a model with a lookup to this model named parent."));
                else if (children[c] is JsonObject skipped && KindChecks.Str(skipped["model"]) is { } skippedKey && models.TryGetValue(skippedKey, out var skippedModel))
                    foreach (var name in skipped["skip"] as JsonArray ?? [])
                        if (skippedModel.Field(KindChecks.Str(name) ?? "") is null) errors.Add(new($"{at}/children/{c}/skip", "unknown-field", "Def_Err_UnknownField", $"'{KindChecks.Str(name)}' is not a field of {skippedKey}."));
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records against the models (<paramref name="models"/>, as they will be published): the model exists, <c>set</c> and <c>match</c> name its fields and never its
    /// status (a status changes through its own flow's transition), and <c>match</c> names fields of <paramref name="source"/>.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> UpdateRecordsAgainstModels(JsonObject root, RecordType source, IReadOnlyDictionary<string, RecordType> models)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "update-records"))
        {
            if (KindChecks.Str(effect["model"]) is not { } key) continue;
            if (!models.TryGetValue(key, out var target)) { errors.Add(new(at + "/model", "unknown-model", "Def_Err_UnknownField", $"The model {key} does not exist.")); continue; }
            var status = ModelFlow.StatusField(target)?.Name;
            foreach (var (slug, _) in effect["set"] as JsonObject ?? [])
                if (slug == status) errors.Add(new($"{at}/set/{slug}", "status-field", "Def_Err_Type", "set never names the status; a status changes through the step of its own workflow (transition)."));
                else if (target.Field(slug) is null) errors.Add(new($"{at}/set/{slug}", "unknown-field", "Def_Err_UnknownField", $"'{slug}' is not a field of {key}."));
            foreach (var (theirs, mine) in effect["match"] as JsonObject ?? [])
                if (RecordFields.Of(target, theirs) is null || (KindChecks.Str(mine)?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) != true && RecordFields.Of(source, KindChecks.Str(mine)) is null))
                    errors.Add(new($"{at}/match/{theirs}", "unknown-field", "Def_Err_UnknownField", $"match names a field of {key} and a field of this model."));
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1266: set-field against the model of the flow: <c>field</c> is a field of it that an effect may write (not its status, not a rollup) and a fixed <c>value</c> fits it. A step with
    /// such an effect is refused when it runs, so it is told before the flow is published.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> SetFieldsAgainstModel(JsonObject root, RecordType model)
    {
        var errors = new List<DefinitionFieldError>();
        var status = ModelFlow.StatusField(model)?.Name;
        foreach (var (effect, at) in OfKind(root, "set-field"))
        {
            if (KindChecks.Str(effect["field"]) is not { } slug) continue;   // told by the shape
            if (model.Field(slug) is not { } field) errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", $"'{slug}' is not a field of the model {model.Key}."));
            else if (slug == status) errors.Add(new(at + "/field", "status-field", "Def_Err_Type", "set-field never names the status; the step itself changes it."));
            else if (field.Rollup is not null) errors.Add(new(at + "/field", "computed-field", "Def_Err_Type", $"'{slug}' is worked out from other records, no effect writes it."));
            else if (!Fits(field, KindChecks.Str(effect["value"]))) errors.Add(new(at + "/value", "wrong-value", "Def_Err_Type", $"The value does not fit the field '{slug}' ({field.Type})."));
        }
        return errors;
    }

    /// <summary>Whether a set-field value can be stored in <paramref name="field"/>; no value (it clears the field), a posted value and the actor's employee are known only when the step runs.</summary>
    private static bool Fits(RecordField field, string? value)
        => value is null || value.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) || (value == ModelFlows.ActorEmployee && field.Type is "number" or "lookup")
            || RecordValues.Convert(field, ModelFlows.SetText(field, value), "user") is not EntityJson.NotConvertible;

    /// <summary>
    /// SCRUM-1266: create-record against the models (<paramref name="models"/>, as they will be published): the model (and the one <c>each</c> reads) exists, and <c>field</c> is a lookup of it
    /// that does not point to another model than <paramref name="source"/>, because the new record keeps the id of this one there.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> CreateRecordsAgainstModels(JsonObject root, RecordType source, IReadOnlyDictionary<string, RecordType> models)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "create-record"))
        {
            if (KindChecks.Str((effect["each"] as JsonObject)?["model"]) is { } each && !models.ContainsKey(each))
                errors.Add(new(at + "/each/model", "unknown-model", "Def_Err_UnknownField", $"The model {each} does not exist."));
            if (KindChecks.Str(effect["model"]) is not { } key) continue;
            if (!models.TryGetValue(key, out var target)) errors.Add(new(at + "/model", "unknown-model", "Def_Err_UnknownField", $"The model {key} does not exist."));
            else if (KindChecks.Str(effect["field"]) is { } link
                && (target.Field(link) is not { Type: "lookup" } back || (back.Target != source.Key && RecordSql.IsModelKey(back.Target, out _, out _))))
                errors.Add(new(at + "/field", "not-a-link", "Def_Err_UnknownField", $"field is a lookup of {key} to {source.Key}: the new record keeps this one there."));
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1304 (E1-B4): the <c>values</c> of each create-record effect name fields of its target model (<paramref name="targets"/>: the models by key, as they will be published; a target
    /// not in it is not checked here).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> ValuesAgainstTargets(JsonObject root, IReadOnlyDictionary<string, RecordType> targets)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (effect, at) in OfKind(root, "create-record"))
            if (effect["values"] is JsonObject values && KindChecks.Str(effect["model"]) is { } key && targets.TryGetValue(key, out var target))
                foreach (var (slug, _) in values.Where(v => target.Field(v.Key) is null))
                    errors.Add(new($"{at}/values/{slug}", "unknown-field", "Def_Err_UnknownField", $"'{slug}' is not a field of {key}."));
        return errors;
    }

    /// <summary>
    /// SCRUM-1304: the checks of a model flow against its model, which <see cref="Validate"/> cannot make without it (run by <see cref="ModelFlowKeyedCheck"/>): a record-field owner names a
    /// <c>user</c> field of the model; B5: each transition's <c>guards</c> are record rules of the model (<see cref="RecordRules.Validate"/>, its pointers rebased from <c>/rules</c> to
    /// <c>/transitions/t/guards</c>, code and message unchanged).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> AgainstModel(JsonObject root, RecordType model)
    {
        var errors = new List<DefinitionFieldError>();
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)
        {
            if (transitions[t] is not JsonObject transition || transition["guards"] is not { } guards) continue;
            var found = new List<DefinitionFieldError>();
            RecordRules.Validate(guards, model, found);
            // SCRUM-1350: a guard is always asked, so it belongs to no rule set
            for (var g = 0; g < ((guards as JsonArray)?.Count ?? 0); g++)
                if (guards[g] is JsonObject guard && guard[RecordRules.SetProperty] is not null) found.Add(new($"/rules/{g}/{RecordRules.SetProperty}", "not-allowed", "Def_Err_Type", "A guard of a step belongs to no rule set."));
            errors.AddRange(found.Select(e => e with { Pointer = Rebased(e.Pointer, t) }));
        }
        var statuses = root["statuses"] as JsonArray ?? [];
        for (var t = 0; t < transitions.Count; t++)   // SCRUM-1250 (G2): a gate of a step is a gate of the model
            if (transitions[t] is JsonObject gated && KindChecks.Str(gated["gate"]) is { } gateName && model.Gates?.Gates.ContainsKey(gateName) != true)
                errors.Add(new($"/transitions/{t}/gate", "unknown-gate", "Def_Err_UnknownField", $"'{gateName}' is not a gate of the model {model.Key}."));
        for (var i = 0; i < statuses.Count; i++)   // SCRUM-1250 (G1): the list field of each-participants is a field of the model
            if ((statuses[i] as JsonObject)?["vote"]?["participants"]?["each"] is { } eachNode && KindChecks.Str(eachNode) is { } eachField && model.Field(eachField) is null)
                errors.Add(new($"/statuses/{i}/vote/participants/each", "unknown-field", "Def_Err_UnknownField", $"'{eachField}' is not a field of the model {model.Key}."));
        for (var i = 0; i < statuses.Count; i++)
            foreach (var (owner, at) in Owners(statuses[i] as JsonObject, $"/statuses/{i}/responsible"))
                if (KindChecks.Str(owner["kind"]) == ShippedResponsible.RecordField && KindChecks.Str(owner["field"]) is { } field && model.Field(field) is not { Type: "user" })
                    errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", $"'{field}' is not a user field of the model {model.Key}."));
        return errors;
    }

    /// <summary>SCRUM-1304 (E1-B5): a pointer of <see cref="RecordRules.Validate"/> on transition <paramref name="t"/>: <c>/rules</c> becomes <c>/transitions/t/guards</c>.</summary>
    public static string Rebased(string pointer, int t)
        => pointer.StartsWith("/rules", StringComparison.Ordinal) ? $"/transitions/{t}/guards" + pointer["/rules".Length..] : pointer;

    /// <summary>
    /// SCRUM-1304 (E1-B5): the start check of each transition's guards, <see cref="RecordRules.Problems"/> over the model with the guards as its rules (a count, settings or lookup naming a model or
    /// a field that does not exist), each prefixed with the transition's slug.
    /// </summary>
    public static IEnumerable<(int Transition, string Problem)> GuardProblems(ModelFlow flow, RecordType model, IReadOnlyDictionary<string, RecordType> types)
    {
        for (var t = 0; t < flow.Transitions.Count; t++)
            if (flow.Transitions[t].Guards is { Count: > 0 } guards)
                foreach (var problem in RecordRules.Problems(model with { Rules = guards }, types).Where(p => !p.Contains("of the computed field", StringComparison.Ordinal)))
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

/// <summary>
/// SCRUM-1304 (E1-B2): the keyed check of a model flow (kind workflow, key <c>m.x</c>): <see cref="SlugWorkflowShape.AgainstModel"/> over the model as it will be published (its open draft, else
/// its published version, as <c>ScreenFieldsCheck</c> reads it). The old workflow document and a flow whose model does not exist yet are left to the other checks.
/// </summary>
public sealed class ModelFlowKeyedCheck(PEMSDbContext db, IServiceProvider services) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (root is null || !SlugWorkflowShape.IsSlugShape(root) || !RecordSql.IsModelKey(key, out _, out _)) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        // SCRUM-1399: a flow beside a record is checked against that record's type, and the flow of a record type against the type that names it
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if ((await ModelAsync(app, KindChecks.Str(root["of"]) ?? key, ct) ?? await FlowPlace.TypeAsync(registry, key, payloadJson, ct)) is not { } model) return [];
        var errors = SlugWorkflowShape.AgainstModel(root, model).ToList();
        if (root["of"] is null && ModelFlow.StatusField(model) is null) errors.Add(new("/statuses", "no-status-field", "Def_Err_UnknownField", $"The model {model.Key} has no field of the type status to keep the status in."));   // SCRUM-1266; a flow beside a record keeps its own
        // SCRUM-1304 (E1-B4): the values of create-record name fields of the target
        var targets = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        var effects = SlugWorkflowShape.EffectsOf(root).ToList();
        foreach (var target in effects.Where(e => KindChecks.Str(e["kind"]) is "create-record" or "update-records")
                     .Concat(effects.SelectMany(e => (e["children"] as JsonArray ?? []).Append(e["each"]).OfType<JsonObject>())).Select(e => KindChecks.Str(e["model"]))   // SCRUM-1304 (E1-B9): the children of a clone
                     .OfType<string>().Distinct(StringComparer.Ordinal))
            if ((target == model.Key ? model : await ModelAsync(app, target, ct)) is { } found) targets[target] = found;
        IEnumerable<DefinitionFieldError> Effects(JsonObject of) =>
        [
            .. SlugWorkflowShape.SetFieldsAgainstModel(of, model), .. SlugWorkflowShape.CreateRecordsAgainstModels(of, model, targets),   // SCRUM-1266
            .. SlugWorkflowShape.ValuesAgainstTargets(of, targets), .. SlugWorkflowShape.UpdateRecordsAgainstModels(of, model, targets),   // SCRUM-1304 (E1-B8)
        ];
        errors.AddRange(Effects(root));
        errors.AddRange(SlugWorkflowShape.OfEnter(root, Effects));   // SCRUM-1069
        errors.AddRange(SlugWorkflowShape.CloneAgainstModels(root, model, targets));           // SCRUM-1304 (E1-B9)
        // SCRUM-1304 (E1-B10): a responsibility owner names a responsibility row
        var keys = (root["statuses"] as JsonArray ?? []).SelectMany(s => SlugWorkflowShape.Owners(s as JsonObject, "")).Select(o => o.Owner)
            .Where(o => KindChecks.Str(o["kind"]) == SlugWorkflowShape.ResponsibilityKind).Select(o => KindChecks.Str(o["key"])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count > 0)
        {
            var known = await db.WorkflowActorResponsibilities.AsNoTracking().Where(r => keys.Contains(r.ResponsibilityKey)).Select(r => r.ResponsibilityKey).ToListAsync(ct);
            errors.AddRange(SlugWorkflowShape.UnknownResponsibilities(root, known.ToHashSet(StringComparer.Ordinal)));
        }
        // SCRUM-1304 (E1-B5): the guards' start check, over the models and record types they name (a model as it will be published, a record type as published)
        if (ModelFlow.Parse(key, payloadJson) is { } flow && flow.Transitions.Any(t => t.Guards.Count > 0))
        {
            var types = new Dictionary<string, RecordType>(StringComparer.Ordinal) { [model.Key] = model };
            var named = flow.Transitions.SelectMany(t => t.Guards).SelectMany(g => g.Counts.Select(c => c.RecordType).Append(g.Settings ?? "").Concat(g.Lookups.Values.Select(f => model.Field(f)?.Target ?? "")));
            foreach (var other in named.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Where(n => !types.ContainsKey(n)))
                if (((RecordSql.IsModelKey(other, out _, out _) ? await ModelAsync(app, other, ct) : null) ?? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(other, ct)) is { } found)
                    types[other] = found;
            foreach (var (index, problem) in SlugWorkflowShape.GuardProblems(flow, model, types))
                errors.Add(new($"/transitions/{index}/guards", "start-problem", "Def_Err_UnknownField", problem));
        }
        return errors;
    }

    /// <summary>The model <paramref name="key"/> (<c>m.x</c>) as it will be published: its open draft, else its published version; null when there is none.</summary>
    public async Task<RecordType?> ModelAsync(string appKey, string key, CancellationToken ct)
    {
        if (!RecordSql.IsModelKey(key, out var module, out var model)) return null;
        var found = await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == SlugKinds.Model && d.Key == key && d.AppKey == appKey)
            .Select(d => new
            {
                Draft = d.Versions.Where(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated).Select(v => v.PayloadJson).FirstOrDefault(),
                Published = d.PublishedVersion != null ? d.PublishedVersion.PayloadJson : null,
            })
            .FirstOrDefaultAsync(ct);
        // SCRUM-1315: a stored model container gives its model
        return (found?.Draft ?? found?.Published) is { } stored && DefinitionSections.FlatOf(SlugKinds.Model, key, stored) is { } payload ? ModelRecords.Parse(module, model, payload) : null;
    }
}
