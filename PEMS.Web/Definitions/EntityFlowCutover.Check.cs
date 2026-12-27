using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

public static partial class EntityFlowCutover
{
    /// <summary>
    /// The keyed check of an EF block against the statuses of the flow it names. A block without <c>entity</c> is not checked here (C2's), unless it has
    /// <c>businessObjectType</c>, which needs <c>entity</c>. No four ends are demanded: the column is the truth (G12).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Check(JsonNode? legacy, IReadOnlyCollection<string> flowStatuses)
    {
        var errors = new List<DefinitionFieldError>();
        if (legacy is not JsonObject o) return errors;
        var hasType = o["businessObjectType"] is not null;
        if (!IsEntityBlock(o))
        {
            if (hasType)
                errors.Required(Root + "/entity", "legacy.businessObjectType needs legacy.entity, the adopted entity whose status column is cut over.");
            return errors;
        }
        if (Slug(o["entity"]) is null) errors.Required(Root + "/entity", "legacy.entity is a non-empty entity name.");
        errors.Expect(o["businessObjectType"], name => Slug(name) is not null, Root + "/businessObjectType",
            "legacy.businessObjectType is a non-empty string.");
        if (!hasType && (o["stages"] is not null || o["workflow"] is not null))
            errors.Required(Root + "/businessObjectType",
                "legacy.stages and legacy.workflow need legacy.businessObjectType: only an entity on WorkflowPlatform has an instance.");

        var flow = new HashSet<string>(flowStatuses, StringComparer.Ordinal);
        CheckValues(o, flowStatuses, flow, errors);
        CheckCases(o["cases"], flow, hasType, errors);
        EntityUnstarted.Check(o["unstarted"], flow, errors);
        CheckStages(o["stages"], flow, errors);
        CheckHistories(o["histories"], errors);
        return errors;
    }

    private static void UnknownStatus(List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "unknown-status", "Def_Err_UnknownStatus", message));

    private static void CheckValues(JsonObject o, IReadOnlyCollection<string> flowStatuses, IReadOnlySet<string> flow, List<DefinitionFieldError> errors)
    {
        var strict = o["cases"] is JsonArray;   // cases decide every row strictly, so a status no stored value names is no gap
        if (o["values"] is not JsonObject values)
        {
            if (!strict) errors.Required(Root + "/values", "legacy.values maps every stored value of the status column to a flow status.");
            return;
        }
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (stored, node) in values)
        {
            var at = Root + "/values/" + JsonPointer.Escape(stored);
            if (Slug(node) is not { } slug) { errors.WrongType(at, $"legacy.values '{stored}' maps to a status slug."); continue; }
            covered.Add(slug);
            if (!flow.Contains(slug)) UnknownStatus(errors, at, $"legacy.values '{stored}' maps to '{slug}', which is not a status of the flow.");
        }
        if (strict) return;
        foreach (var status in flowStatuses.Where(s => !covered.Contains(s)))
            errors.Add(new(Root + "/values", "uncovered-status", "Def_Err_UncoveredStatus", $"No stored value maps to the flow status '{status}'."));
    }

    private static void CheckStages(JsonNode? node, IReadOnlySet<string> flow, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, n => n is JsonObject, Root + "/stages", "legacy.stages is an object: old stage to flow status.");
        foreach (var (stage, status) in node as JsonObject ?? [])
            if (Slug(status) is not { } slug || !flow.Contains(slug))
                UnknownStatus(errors, Root + "/stages/" + JsonPointer.Escape(stage), $"legacy.stages '{stage}' maps to a status that is not in the flow.");
    }

    private static void CheckHistories(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, n => n is JsonArray, Root + "/histories", "legacy.histories is a list.");
        foreach (var (entry, at) in Entries(node, Root + "/histories"))
        {
            if (entry is not JsonObject history) { errors.WrongType(at, "A legacy.histories entry is an object."); continue; }
            foreach (var name in new[] { "table", "key", "to", "at" })
                if (Slug(history[name]) is null) errors.Required(at + "/" + name, $"A legacy.histories entry names its '{name}' column.");
            foreach (var name in new[] { "from", "by", "comment" })
                errors.Expect(history[name], n => Slug(n) is not null, at + "/" + name, $"'{name}' is a column name.");
        }
    }

    /// <summary>Each case is an object with a flow <c>status</c>, an optional text (or null) <c>value</c> and <c>stage</c>, and an optional list of role texts
    /// <c>open</c>.</summary>
    private static void CheckCases(JsonNode? node, IReadOnlySet<string> flow, bool hasType, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, n => n is JsonArray, Root + "/cases", "legacy.cases is a list of { value, stage, open, status }.");
        if (node is JsonArray { Count: 0 }) errors.Required(Root + "/cases", "legacy.cases lists at least one case.");
        foreach (var (entry, at) in Entries(node, Root + "/cases"))
        {
            if (entry is not JsonObject c) { errors.WrongType(at, "A case is an object."); continue; }
            foreach (var (name, _) in c)
                if (name is not ("value" or "stage" or "open" or "status")) errors.Unknown(at + "/" + name, $"'{name}' is not a property of a case.");
            if (Slug(c["status"]) is not { } status || !flow.Contains(status))
                UnknownStatus(errors, at + "/status", "A case names the flow status the row gets.");
            foreach (var name in new[] { "value", "stage" })
                errors.Expect(c[name], n => Str(n) is not null, at + "/" + name, $"'{name}' is a text, or null.");
            if (c.ContainsKey("stage") && !hasType)
                errors.Required(at + "/stage", "A case with stage needs legacy.businessObjectType: only an entity on WorkflowPlatform has an instance.");
            errors.Expect(c["open"], n => n is JsonArray roles
                && roles.All(r => Str(r) is { Length: > 0 }), at + "/open", "open lists the roles of the open lines, one text per line.");
        }
    }

    /// <summary>The entries of a list, each with its place in the definition.</summary>
    private static IEnumerable<(JsonNode? Entry, string At)> Entries(JsonNode? list, string at)
        => (list as JsonArray ?? []).Select((entry, i) => (entry, at + "/" + i.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>
/// the keyed check of a model flow's EF <c>legacy</c> block (one with <c>entity</c>), run on validate and publish with the other checks of kind
/// <c>workflow</c>. A block without <c>entity</c> is C2's (its four ends), except one with <c>businessObjectType</c>, which needs <c>entity</c> and is refused
/// here. The flow's own statuses are those of its payload.
/// </summary>
public sealed class EntityFlowCheck : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
        => Task.FromResult(ProblemsOf(payloadJson));

    private static IReadOnlyList<DefinitionFieldError> ProblemsOf(string payloadJson)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return []; }
        if (root?["legacy"] is not JsonObject legacy || !SlugWorkflowShape.IsSlugShape(root)) return [];
        return EntityFlowCutover.Check(legacy,
            Objects(root["statuses"]).Select(s => Str(s["slug"])).OfType<string>().Distinct(StringComparer.Ordinal).ToList());
    }
}
