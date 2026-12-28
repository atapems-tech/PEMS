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
        if (Unnamed("A workflow", titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var model = await FindAsync(reference);
        if (model is null || model.Kind != SlugKinds.Model || !Slug.TryParseKey(SlugKinds.Model, model.Key, out _, out _, out var modelSlug))
            return (false, $"The model {reference} does not exist.");
        if (await ServedDefinitions.FindAsync(definitions, model.AppKey, SlugKinds.Workflow, model.Key) is not null)
            return (false, "The model already has its workflow (one workflow per model).");
        var s = Clean(slug) ?? Slug.FromName(titleEn);
        var check = Slug.Check(SlugKinds.Workflow, s, []);
        if (!check.Available) return (false, Refusal("workflow", check, "the workflows"));
        var payload = new JsonObject
        {
            [DefinitionSections.Flow] = new JsonObject { ["slug"] = s, ["model"] = modelSlug },
            ["statuses"] = new JsonArray(), ["transitions"] = new JsonArray(),
        };
        return await CreateAsync(DefinitionSections.Flow, model.Key, model.AppKey, titleEn, titleFa, payload, "workflow " + s, actor);
    }

    public Task<(bool Success, string? Error)> SaveWorkflowStatusAsync(string reference, string? self, string? slug, string titleEn, string titleFa,
        string? initial, string? final, string actor,
        string? tone = null)
    {
        if (Unnamed("A status", titleEn, titleFa) is { } unnamed) return Refuse(unnamed);
        if (!IsKind(reference, SlugKinds.Workflow)) return Refuse("Statuses belong to a workflow.");
        return EditAsync(reference, actor, "Designer: status " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), (root, published) =>
        {
            var statuses = ListIn(root, "statuses");
            return SaveNamed(statuses, SlugKinds.Status, "the statuses of the workflow", self, slug, titleEn, titleFa, status =>
            {
                // A status that is not published yet was renamed: the transitions that leave or reach it follow
                if (Clean(self) is { } old && Str(status["slug"]) is { } now && now != old)
                    foreach (var t in Items(root, "transitions"))
                    {
                        if (t["from"] is JsonArray sources)
                            for (var i = 0; i < sources.Count; i++)
                                if (Str(sources[i]) == old) sources[i] = now;
                        if (Str(t["to"]) == old) t["to"] = now;
                    }
                if (IsOn(initial))
                    foreach (var other in statuses.OfType<JsonObject>()) other.Remove("initial");
                Keep(status, "initial", IsOn(initial) ? true : null);
                Keep(status, "final", IsOn(final) ? true : null);
                if (Clean(tone) is { } colour) SetTone(status, colour);
                return null;
            }, Slug.SlugsIn(published?["statuses"]));
        });
    }

    public async Task<(bool Success, string? Error)> SaveNextStatusAsync(string reference, string after, string titleEn, string titleFa, string? final,
        string? tone, string stepEn, string stepFa,
        string? roles, string actor)
    {
        if ((Unnamed("The status", titleEn, titleFa) ?? Unnamed("The step", stepEn, stepFa)) is { } unnamed) return (false, unnamed);
        return await EditAsync(reference, actor, "Designer: status after " + after, (root, _) =>
        {
            if (root["statuses"] is not JsonArray statuses || BySlug(statuses, after) is not { } before) return Gone;
            var transitions = ListIn(root, "transitions");
            string? reached = null;
            var wrong = SaveNamed(statuses, SlugKinds.Status, "the statuses of the workflow", null, null, titleEn, titleFa, status =>
            {
                if (IsOn(final)) status["final"] = true;
                if (Clean(tone) is { } colour) SetTone(status, colour);
                reached = Str(status["slug"]);
                return null;
            });
            if (wrong is not null) return wrong;
            before.Remove("final");   // something follows it now
            return SaveNamed(transitions, SlugKinds.Transition, "the transitions of the workflow", null, null, stepEn, stepFa, step =>
            {
                step["from"] = Words([after]);
                step["to"] = reached;
                return SetRoles(step, "roles", roles);
            });
        });
    }

    private static void SetTone(JsonObject status, string tone) => Keep(status, "tone", tone == "auto" ? null : tone);

    /// <summary>The condition a form gives as rows; what was not changed stays as it is written in the draft.</summary>
    private async Task<(string? Expression, string? Error)> ConditionAsync(string reference, string? self, string? text, string? match, string? lines)
    {
        var rows = new RowCondition(Clean(match) == "any", ConditionRows.FromLines(lines));
        if (rows.Rows.Count == 0) return (Clean(text), null);
        if (Clean(text) is not null) return (null, "Write the condition either as rows or as text, not both.");
        var (_, flow, _) = await ReadAsync(reference);
        var written = Str(BySlug(Items(flow, "transitions"), Clean(self))?["condition"]);
        if (written is not null && ConditionRows.Read(written) is { } same && same.Rows.SequenceEqual(rows.Rows) && (same.Any == rows.Any
            || same.Rows.Count == 1)) return (written, null);
        var (_, model, _) = await ReadAsync(ModelOf(reference));
        var types = Items(model, "fields").Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"]))
            .ToDictionary(f => Str(f["slug"])!, f => Str(f["type"]) ?? "text");
        try { return (ConditionRows.Write(rows, field => types.GetValueOrDefault(field)), null); }
        catch (FormatException e) { return (null, e.Message); }
    }

    public async Task<(bool Success, string? Error)> SaveWorkflowTransitionAsync(string reference, string? self, string? slug, string titleEn, string titleFa,
        string fromStatuses, string toStatus, string? roles,
        string? condition, string actor, string? conditionMatch = null, string? conditionRows = null)
    {
        if (Unnamed("A transition", titleEn, titleFa) is { } unnamed) return (false, unnamed);
        if (!IsKind(reference, SlugKinds.Workflow)) return (false, "Transitions belong to a workflow.");
        var leaves = (fromStatuses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToList();
        var reaches = Clean(toStatus);
        if (leaves.Count == 0 || reaches is null) return (false, "A transition leaves one status or more and reaches one status.");
        var (expression, wrong) = await ConditionAsync(reference, self, condition, conditionMatch, conditionRows);
        if (wrong is not null) return (false, wrong);
        if (expression is { Length: > MaxFormula }) return (false, $"A condition is at most {MaxFormula} characters.");
        if (expression is not null)
        {
            try { ExpressionCompiler.Compile(expression, ConditionRoots); }
            catch (ExpressionException e) { return (false, "The condition is not a valid expression over record and user: " + e.Message); }
        }
        return await EditAsync(reference, actor, "Designer: transition " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), (root, published) =>
        {
            var known = Slug.SlugsIn(root["statuses"]).ToHashSet(StringComparer.Ordinal);
            if (leaves.Concat([reaches]).FirstOrDefault(x => !known.Contains(x)) is { } unknown) return $"'{unknown}' is not a status of the workflow.";
            var transitions = ListIn(root, "transitions");
            return SaveNamed(transitions, SlugKinds.Transition, "the transitions of the workflow", self, slug, titleEn, titleFa, transition =>
            {
                transition["from"] = Words(leaves);
                transition["to"] = reaches;
                Keep(transition, "condition", expression);
                return SetRoles(transition, "roles", roles);
            }, Slug.SlugsIn(published?["transitions"]));
        });
    }

    public Task<(bool Success, string? Error)> AddWorkflowEffectAsync(string reference, string item, string kind, string? field, string? value,
        string? model, string? roles,
        string? textEn, string? textFa, string actor)
    {
        if (!IsKind(reference, SlugKinds.Workflow)) return Refuse("Effects belong to a transition of a workflow.");
        var effect = new JsonObject { ["kind"] = Clean(kind) };
        switch (Clean(kind))
        {
            case "set-field":
                if (!Slug.IsValid(Clean(field))) return Refuse("A set-field effect names the field of the model.");
                effect["field"] = Clean(field);
                if (Clean(value) is { } v) effect["value"] = v.Length <= MaxFormula ? v : v[..MaxFormula];
                break;
            case "create-record":
                if (!Slug.TryParseKey(SlugKinds.Model, Clean(model), out _, out _, out _))
                    return Refuse("A create-record effect names the model as module.model.");
                effect["model"] = Clean(model);
                break;
            case "notify":
                if (SetRoles(effect, "roles", roles) is { } bad) return Refuse(bad);
                if (!effect.ContainsKey("roles")) return Refuse("A notify effect names the roles it tells.");
                if (Halved("The text", textEn, textFa) is { } halved) return Refuse(halved);
                if (Clean(textEn) is { } en) effect["text"] = InBoth(en, textFa!);
                break;
            default:
                return Refuse("The kind of an effect is set-field, create-record or notify.");
        }
        var transitionSlug = Clean(item);
        return EditAsync(reference, actor, $"Designer: effect of {transitionSlug}", root =>
        {
            var transition = BySlug(Items(root, "transitions"), transitionSlug);
            if (transition is null) return $"The workflow has no transition '{transitionSlug}'.";
            ListIn(transition, "effects").Add(effect);
            return null;
        });
    }

    private static bool IsKind(string reference, string kind) => (reference ?? "").Split(':', 3) is [_, var k, _] && k == kind;

    private static string Describe(JsonObject effect) => Str(effect["kind"]) switch
    {
        "set-field" => $"{Str(effect["field"])} = {Str(effect["value"]) ?? ""}".Trim(),
        "create-record" => "→ " + Str(effect["model"]),
        "notify" => "→ " + Join(effect["roles"]),
        _ => "",
    };
}
