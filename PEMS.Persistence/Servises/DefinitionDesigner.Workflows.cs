using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The workflow designer.</summary>
public sealed partial class DefinitionDesigner
{
    private const int MaxFormula = 2000;
    private static readonly string[] ConditionRoots = ["record", "user"];

    public async Task<(bool Success, string? Error)> CreateWorkflowAsync(string reference, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Unnamed(titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var model = await FindAsync(reference);
        if (model is null || model.Kind != SlugKinds.Model || !Slug.TryParseKey(SlugKinds.Model, model.Key, out _, out _, out _))
            return (false, Say("package.definitionDoesNotExist", reference));
        if (await ServedDefinitions.FindAsync(definitions, model.AppKey, SlugKinds.Flow, model.Key) is not null)
            return (false, Say("designer.modelHasWorkflow"));
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Flow, s, []);
        if (!check.Available) return (false, Refusal(check));
        return await EditAsync($"{model.AppKey}:{model.Kind}:{model.Key}{ServedDefinitions.StoredMark}", actor, "Designer: workflow " + s, root =>
        {
            var entry = NestedDefinitions.EntryIn(root, new(NestedDefinitions.SectionOf(SlugKinds.Model)!, SlugKinds.Flow, model.Key), make: true)!;
            entry["title"] = InBoth(titleEn, titleFa);
            entry["payload"] = NestedDefinitions.New(SlugKinds.Flow, s);
            return null;
        });
    }

    public Task<(bool Success, string? Error)> SaveWorkflowStatusAsync(string reference, WorkflowStatusInput input, string actor)
    {
        if (Unnamed(input.TitleEn, input.TitleFa) is { } unnamed) return Refuse(unnamed);
        if (!IsKind(reference, SlugKinds.Flow)) return Refuse(Say("designer.statusesBelongToWorkflow"));
        return EditAsync(reference, actor, "Designer: status " + (Clean(input.Self) ?? Clean(input.Slug) ?? Slug.FromName(input.TitleEn)), (root, published) =>
        {
            var statuses = ListIn(root, "statuses");
            return SaveNamed(statuses, SlugKinds.Status, input.Self, input.Slug, input.TitleEn, input.TitleFa, status =>
            {
                // A status that is not published yet was renamed: the transitions that leave or reach it follow
                if (Clean(input.Self) is { } old && Str(status["slug"]) is { } now && now != old)
                    foreach (var t in Items(root, "transitions"))
                    {
                        if (t["from"] is JsonArray sources)
                            for (var i = 0; i < sources.Count; i++)
                                if (Str(sources[i]) == old) sources[i] = now;
                        if (Str(t["to"]) == old) t["to"] = now;
                    }
                if (IsOn(input.Initial))
                    foreach (var other in statuses.OfType<JsonObject>()) other.Remove("initial");
                Keep(status, "initial", IsOn(input.Initial) ? true : null);
                Keep(status, "final", IsOn(input.Final) ? true : null);
                if (Clean(input.Tone) is { } colour) SetTone(status, colour);
                return null;
            }, Slug.SlugsIn(published?["statuses"]));
        });
    }

    public async Task<(bool Success, string? Error)> SaveNextStatusAsync(string reference, NextStatusInput input, string actor)
    {
        if ((Unnamed(input.TitleEn, input.TitleFa) ?? Unnamed(input.StepEn, input.StepFa, "designer.stepNameInBoth")) is { } unnamed) return (false, unnamed);
        return await EditAsync(reference, actor, "Designer: status after " + input.After, (root, _) =>
        {
            if (root["statuses"] is not JsonArray statuses || BySlug(statuses, input.After) is not { } before) return Gone;
            var transitions = ListIn(root, "transitions");
            string? reached = null;
            var wrong = SaveNamed(statuses, SlugKinds.Status, null, null, input.TitleEn, input.TitleFa, status =>
            {
                if (IsOn(input.Final)) status["final"] = true;
                if (Clean(input.Tone) is { } colour) SetTone(status, colour);
                reached = Str(status["slug"]);
                return null;
            });
            if (wrong is not null) return wrong;
            before.Remove("final");   // something follows it now
            return SaveNamed(transitions, SlugKinds.Transition, null, null, input.StepEn, input.StepFa, step =>
            {
                step["from"] = Words([input.After]);
                step["to"] = reached;
                return SetRoles(step, "roles", input.Roles);
            });
        });
    }

    private static void SetTone(JsonObject status, string tone) => Keep(status, "tone", tone == "auto" ? null : tone);

    /// <summary>The condition a form gives as rows; what was not changed stays as it is written in the draft.</summary>
    private async Task<(string? Expression, string? Error)> ConditionAsync(string reference, string? self, string? text, string? match, string? lines)
    {
        var rows = new RowCondition(Clean(match) == "any", ConditionRows.FromLines(lines));
        if (rows.Rows.Count == 0) return (Clean(text), null);
        if (Clean(text) is not null) return (null, Say("designer.conditionRowsOrText"));
        var (_, flow, _) = await ReadAsync(reference);
        var written = Str(BySlug(Items(flow, "transitions"), Clean(self))?["condition"]);
        if (written is not null && ConditionRows.Read(written) is { } same && same.Rows.SequenceEqual(rows.Rows) && (same.Any == rows.Any
            || same.Rows.Count == 1)) return (written, null);
        var (_, model, _) = await ReadAsync(await FlowsOfModel.ModelOfAsync(definitions, reference));
        var types = Items(model, "fields").Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"]))
            .ToDictionary(f => Str(f["slug"])!, f => Str(f["type"]) ?? "text");
        try { return (ConditionRows.Write(rows, field => types.GetValueOrDefault(field)), null); }
        catch (FormatException e) { return (null, e.Message); }
    }

    public async Task<(bool Success, string? Error)> SaveWorkflowTransitionAsync(string reference, WorkflowTransitionInput input, string actor)
    {
        if (Unnamed(input.TitleEn, input.TitleFa) is { } unnamed) return (false, unnamed);
        if (!IsKind(reference, SlugKinds.Flow)) return (false, Say("designer.transitionsBelongToWorkflow"));
        var leaves = (input.From ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToList();
        var reaches = Clean(input.To);
        if (leaves.Count == 0 || reaches is null) return (false, Say("designer.transitionFromTo"));
        var (expression, wrong) = await ConditionAsync(reference, input.Self, input.ConditionText, input.ConditionMatch, input.ConditionRows);
        if (wrong is not null) return (false, wrong);
        if (expression is { Length: > MaxFormula }) return (false, Say("designer.conditionTooLong", MaxFormula));
        if (expression is not null)
        {
            try { ExpressionCompiler.Compile(expression, ConditionRoots); }
            catch (ExpressionException e) { return (false, Say("designer.conditionNotValid", Finding(IsPersian, e.Code, e.Message))); }
        }
        if (Clean(input.Self) is { } own && await IsUsedAsync(reference, "transitions", own)) input = input with { Slug = null };   // its roles would lose it
        return await EditAsync(reference, actor, "Designer: transition " + (Clean(input.Self) ?? Clean(input.Slug) ?? Slug.FromName(input.TitleEn)), (root, published) =>
        {
            var known = Slug.SlugsIn(root["statuses"]).ToHashSet(StringComparer.Ordinal);
            if (leaves.Concat([reaches]).FirstOrDefault(x => !known.Contains(x)) is { } unknown) return Say("designer.statusUnknown", unknown);
            var transitions = ListIn(root, "transitions");
            return SaveNamed(transitions, SlugKinds.Transition, input.Self, input.Slug, input.TitleEn, input.TitleFa, transition =>
            {
                transition["from"] = Words(leaves);
                transition["to"] = reaches;
                Keep(transition, "condition", expression);
                return SetRoles(transition, "roles", input.Roles);
            }, Slug.SlugsIn(published?["transitions"]));
        });
    }

    public Task<(bool Success, string? Error)> AddWorkflowEffectAsync(string reference, WorkflowEffectInput input, string actor)
    {
        if (!IsKind(reference, SlugKinds.Flow)) return Refuse(Say("designer.effectsBelongToTransition"));
        var (effects, wrong) = Clean(input.Kind) switch
        {
            "set-field" => FieldsSet(input),
            "create-record" => RowWritten(input, "values", false),
            "update-records" => RowWritten(input, "set", true),
            "notify" => PeopleTold(input),
            _ => ([], Say("designer.effectKinds")),
        };
        if (wrong is not null) return Refuse(wrong);
        var transitionSlug = Clean(input.Item);
        return EditAsync(reference, actor, $"Designer: effect of {transitionSlug}", root =>
        {
            if (BySlug(Items(root, "transitions"), transitionSlug) is not { } transition) return Say("designer.noTransition", transitionSlug);
            foreach (var effect in effects) ListIn(transition, "effects").Add(effect);
            return null;
        });
    }

    // one effect for each row: a step writes a field of its record at a time, in the order of the rows
    private static (List<JsonObject> Effects, string? Wrong) FieldsSet(WorkflowEffectInput input)
    {
        var (rows, wrong) = ValuesOf(input.Own);
        return (rows.Select(row => row.Value is null ? new JsonObject { ["kind"] = "set-field", ["field"] = row.Key }
            : new JsonObject { ["kind"] = "set-field", ["field"] = row.Key, ["value"] = row.Value }).ToList(), wrong);
    }

    private static (List<JsonObject> Effects, string? Wrong) RowWritten(WorkflowEffectInput input, string written, bool existing)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, Clean(input.Target), out _, out _, out _)) return ([], Say("designer.effectNeedsModel"));
        var (rows, wrong) = ValuesOf(input.Theirs);
        if (wrong is not null) return ([], wrong);
        string? link = rows.FirstOrDefault(row => row.Value == ValueRows.ThisRecord).Key;
        if (link is null && existing) return ([], Say("designer.effectNeedsLink"));
        var effect = new JsonObject { ["kind"] = Clean(input.Kind), ["model"] = Clean(input.Target) };
        if (existing) effect["match"] = new JsonObject { [link!] = "id" };
        else if (link is not null) effect["field"] = link;
        effect[written] = new JsonObject(rows.Where(row => row.Key != link).Select(row => KeyValuePair.Create(row.Key, (JsonNode?)(row.Value ?? "null"))));
        return ([effect], null);
    }

    private static (List<JsonObject> Effects, string? Wrong) PeopleTold(WorkflowEffectInput input)
    {
        var effect = new JsonObject { ["kind"] = "notify" };
        if (SetRoles(effect, "roles", input.Roles) is { } bad) return ([], bad);
        if (!effect.ContainsKey("roles")) return ([], Say("designer.effectNeedsRoles"));
        if (Halved(input.TextEn, input.TextFa) is { } halved) return ([], halved);
        if (Clean(input.TextEn) is { } en) effect["text"] = InBoth(en, input.TextFa!);
        return ([effect], null);
    }

    /// <summary>The rows of values as expressions; refused whole when one of them is not valid, so nothing is cut or lost.</summary>
    private static (IReadOnlyList<KeyValuePair<string, string?>> Rows, string? Wrong) ValuesOf(string? lines)
    {
        var rows = ValueRows.Read(lines);
        if (rows.Count == 0 || rows.Any(row => !Slug.IsValid(row.Key))) return ([], Say("designer.effectNeedsField"));
        if (rows.GroupBy(row => row.Key).FirstOrDefault(same => same.Count() > 1) is { } twice) return ([], Say("designer.effectFieldTwice", twice.Key));
        foreach (var (field, value) in rows)
        {
            if (value is null) continue;
            if (value.Length > MaxFormula) return ([], Say("designer.effectValueTooLong", field, MaxFormula));
            if (!ExpressionCompiler.TryCompile(value, out _, out var error, ValueRows.Roots)) return ([], Say("designer.effectValueNotValid", field, Finding(IsPersian, error!.Code, error.Message)));
        }
        return (rows, null);
    }

    private static bool IsKind(string reference, string kind) => (reference ?? "").Split(':', 3) is [_, var k, _] && k == kind;
}
