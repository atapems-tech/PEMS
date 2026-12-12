using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1300 (E2-IC1a of SCRUM-1250, spec IC1 and ruling 3): the cut-over of an EF entity flow, pure. A model's `legacy` block with `entity` names an adopted dbo entity whose status is its own
// column, written by its service. Its `values` map turns every stored value into a flow status slug (case sensitive), its `histories` import the `*StatusHistory` rows as `legacy: true` history
// rows, and the column decides first: the instance only supplies the open task. A block without `entity` is a record-workflow block and stays C2's. Nothing here is registered (IC1b does that).

/// <summary>One stored column value and the flow status it maps to; an unmapped value keeps its stored text as its status.</summary>
public sealed record EntityValue(string Stored, string Status, bool Mapped);

/// <summary>One <c>legacy.histories</c> entry: a <c>*StatusHistory</c> table and the names of its columns.</summary>
public sealed record EntityHistoryMap(string Table, string Key, string? From, string To, string? By, string At, string? Comment);

/// <summary>One model history row; <see cref="Legacy"/> marks a row imported from a <c>*StatusHistory</c> table.</summary>
public sealed record EntityHistoryRow(string Key, string? From, string To, string? By, DateTime At, string? Comment, bool Legacy);

/// <summary>The merged history (time order, not de-duplicated) and what could not be mapped.</summary>
public sealed record EntityHistoryResult(IReadOnlyList<EntityHistoryRow> Rows, int UnknownUsers, int UnmappedValues);

/// <summary>The cut-over decision for one entity row: whether it applies, the status it gets, whether an instance step runs, and the report line (null when nothing is reported).</summary>
public sealed record EntityDecision(bool Applies, string? Status, bool InstanceStep, string? Report);

/// <summary>A parsed EF <c>legacy</c> block.</summary>
public sealed record EntityFlowLegacy(string Entity, string? BusinessObjectType, string? Workflow, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Stages, IReadOnlyList<EntityHistoryMap> Histories)
{
    /// <summary>Only an entity that runs on WorkflowPlatform has an instance (and an open task) to carry over.</summary>
    public bool HasInstanceStep => BusinessObjectType is not null;
}

public static class EntityFlowCutover
{
    private const string Root = "/legacy";

    /// <summary>True for a <c>legacy</c> block with <c>entity</c>: an EF entity flow, checked and cut over here and skipped by C2.</summary>
    public static bool IsEntityBlock(JsonNode? legacy) => legacy is JsonObject o && o["entity"] is not null;

    /// <summary>The EF block, or null for a block without <c>entity</c> (a record workflow, C2's).</summary>
    public static EntityFlowLegacy? Parse(JsonNode? legacy)
    {
        if (!IsEntityBlock(legacy)) return null;
        var o = (JsonObject)legacy!;
        var histories = new List<EntityHistoryMap>();
        if (o["histories"] is JsonArray list)
            foreach (var h in list.OfType<JsonObject>())
                histories.Add(new EntityHistoryMap(Text(h, "table") ?? "", Text(h, "key") ?? "", Text(h, "from"), Text(h, "to") ?? "", Text(h, "by"), Text(h, "at") ?? "", Text(h, "comment")));
        return new EntityFlowLegacy(Text(o, "entity") ?? "", Text(o, "businessObjectType"), Text(o, "workflow"), Map(o["values"]), Map(o["stages"]), histories);
    }

    /// <summary>The flow status of a stored value, through the explicit <c>values</c> map (ordinal: the case mapping is explicit). Unmapped: the stored value, unchanged.</summary>
    public static EntityValue ValueOf(EntityFlowLegacy legacy, string stored)
        => legacy.Values.TryGetValue(stored, out var slug) ? new EntityValue(stored, slug, true) : new EntityValue(stored, stored, false);

    /// <summary>
    /// The column decides first. An instance of another business-object type is left alone. An unmapped value is reported and left unchanged. When the instance's stage disagrees with the
    /// mapped status, the row is reported and the column wins; the instance then only supplies the open task (<see cref="EntityDecision.InstanceStep"/>).
    /// </summary>
    public static EntityDecision Decide(EntityFlowLegacy legacy, string? stored, string? instanceType, string? instanceStage)
    {
        if (instanceType is not null && !string.Equals(instanceType, legacy.BusinessObjectType, StringComparison.Ordinal))
            return new EntityDecision(false, null, false, null);
        var instanceStep = legacy.HasInstanceStep && instanceType is not null;
        if (stored is null) return new EntityDecision(true, null, instanceStep, $"{legacy.Entity}: the status column is empty; left unchanged.");
        var value = ValueOf(legacy, stored);
        if (!value.Mapped) return new EntityDecision(true, stored, instanceStep, $"{legacy.Entity}: the stored value '{stored}' is not in legacy.values; left unchanged.");
        string? report = null;
        if (instanceStep && instanceStage is not null)
        {
            if (!legacy.Stages.TryGetValue(instanceStage, out var stageStatus))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' is not in legacy.stages; the column '{stored}' ({value.Status}) wins.";
            else if (!string.Equals(stageStatus, value.Status, StringComparison.Ordinal))
                report = $"{legacy.Entity}: the instance stage '{instanceStage}' ({stageStatus}) disagrees with the column '{stored}' ({value.Status}); the column wins.";
        }
        return new EntityDecision(true, value.Status, instanceStep, report);
    }

    /// <summary>
    /// The rows of one <c>*StatusHistory</c> table as <c>legacy: true</c> history rows, merged with the existing rows in time order (stable, not de-duplicated: G13). Statuses map through
    /// <c>values</c> (unmapped ones are kept and counted); <c>by</c> is an employee id, looked up to a user name like C2's <c>employee</c> (unknown ones are counted).
    /// </summary>
    public static EntityHistoryResult HistoryOf(EntityFlowLegacy legacy, EntityHistoryMap map, IEnumerable<IReadOnlyDictionary<string, object?>> rows,
        IEnumerable<EntityHistoryRow> existing, Func<object?, string?> userOf)
    {
        int unknownUsers = 0, unmapped = 0;
        string? Status(object? raw)
        {
            var text = Convert.ToString(raw, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(text)) return null;
            var value = ValueOf(legacy, text);
            if (!value.Mapped) unmapped++;
            return value.Status;
        }
        var merged = new List<EntityHistoryRow>(existing);
        foreach (var row in rows)
        {
            string? by = null;
            if (map.By is not null && Cell(row, map.By) is { } id)
            {
                by = userOf(id);
                if (by is null) unknownUsers++;
            }
            var comment = map.Comment is not null && Cell(row, map.Comment) is { } note ? Convert.ToString(note, CultureInfo.InvariantCulture) : null;
            merged.Add(new EntityHistoryRow(Convert.ToString(Cell(row, map.Key), CultureInfo.InvariantCulture) ?? "", map.From is null ? null : Status(Cell(row, map.From)),
                Status(Cell(row, map.To)) ?? "", by, Time(Cell(row, map.At)), comment, Legacy: true));
        }
        return new EntityHistoryResult(merged.OrderBy(r => r.At).ToList(), unknownUsers, unmapped);
    }

    /// <summary>
    /// The keyed check of an EF block against the statuses of the flow it names. A block without <c>entity</c> is not checked here (C2's), unless it has <c>businessObjectType</c>, which needs
    /// <c>entity</c>. No four ends are demanded: the column is the truth (G12).
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Check(JsonNode? legacy, IReadOnlyCollection<string> flowStatuses)
    {
        var errors = new List<DefinitionFieldError>();
        if (legacy is not JsonObject o) return errors;
        var hasType = o["businessObjectType"] is not null;
        if (!IsEntityBlock(o))
        {
            if (hasType) errors.Add(Error(Root + "/entity", "required", "Def_Err_Required", "legacy.businessObjectType needs legacy.entity, the adopted entity whose status column is cut over."));
            return errors;
        }
        if (string.IsNullOrWhiteSpace(Text(o, "entity"))) errors.Add(Error(Root + "/entity", "required", "Def_Err_Required", "legacy.entity is a non-empty entity name."));
        if (hasType && string.IsNullOrWhiteSpace(Text(o, "businessObjectType")))
            errors.Add(Error(Root + "/businessObjectType", "wrong-type", "Def_Err_Type", "legacy.businessObjectType is a non-empty string."));
        if (!hasType && (o["stages"] is not null || o["workflow"] is not null))
            errors.Add(Error(Root + "/businessObjectType", "required", "Def_Err_Required", "legacy.stages and legacy.workflow need legacy.businessObjectType: only an entity on WorkflowPlatform has an instance."));

        var flow = new HashSet<string>(flowStatuses, StringComparer.Ordinal);
        if (o["values"] is not JsonObject values)
            errors.Add(Error(Root + "/values", "required", "Def_Err_Required", "legacy.values maps every stored value of the status column to a flow status."));
        else
        {
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (stored, node) in values)
            {
                var at = Root + "/values/" + JsonPointer.Escape(stored);
                if (Slug(node) is not { } slug) { errors.Add(Error(at, "wrong-type", "Def_Err_Type", $"legacy.values '{stored}' maps to a status slug.")); continue; }
                covered.Add(slug);
                if (!flow.Contains(slug)) errors.Add(Error(at, "unknown-status", "Def_Err_UnknownStatus", $"legacy.values '{stored}' maps to '{slug}', which is not a status of the flow."));
            }
            foreach (var status in flowStatuses.Where(s => !covered.Contains(s)))
                errors.Add(Error(Root + "/values", "uncovered-status", "Def_Err_UncoveredStatus", $"No stored value maps to the flow status '{status}'."));
        }

        if (o["stages"] is JsonObject stages)
        {
            foreach (var (stage, node) in stages)
                if (Slug(node) is not { } slug || !flow.Contains(slug))
                    errors.Add(Error(Root + "/stages/" + JsonPointer.Escape(stage), "unknown-status", "Def_Err_UnknownStatus", $"legacy.stages '{stage}' maps to a status that is not in the flow."));
        }
        else if (o["stages"] is not null) errors.Add(Error(Root + "/stages", "wrong-type", "Def_Err_Type", "legacy.stages is an object: old stage to flow status."));

        if (o["histories"] is JsonArray histories)
        {
            for (var i = 0; i < histories.Count; i++)
            {
                var at = Root + "/histories/" + i.ToString(CultureInfo.InvariantCulture);
                if (histories[i] is not JsonObject h) { errors.Add(Error(at, "wrong-type", "Def_Err_Type", "A legacy.histories entry is an object.")); continue; }
                foreach (var name in new[] { "table", "key", "to", "at" })
                    if (string.IsNullOrWhiteSpace(Text(h, name))) errors.Add(Error(at + "/" + name, "required", "Def_Err_Required", $"A legacy.histories entry names its '{name}' column."));
                foreach (var name in new[] { "from", "by", "comment" })
                    if (h[name] is not null && string.IsNullOrWhiteSpace(Text(h, name))) errors.Add(Error(at + "/" + name, "wrong-type", "Def_Err_Type", $"'{name}' is a column name."));
            }
        }
        else if (o["histories"] is not null) errors.Add(Error(Root + "/histories", "wrong-type", "Def_Err_Type", "legacy.histories is a list."));
        return errors;
    }

    private static DefinitionFieldError Error(string pointer, string code, string key, string message) => new(pointer, code, key, message);

    private static string? Text(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Slug(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static IReadOnlyDictionary<string, string> Map(JsonNode? node)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is JsonObject o)
            foreach (var (k, v) in o)
                if (Slug(v) is { } s) map[k] = s;
        return map;
    }

    private static object? Cell(IReadOnlyDictionary<string, object?> row, string column) => row.TryGetValue(column, out var v) && v is not DBNull ? v : null;

    /// <summary>
    /// The select of one <c>legacy.histories</c> table, with the columns in the order key, from, to, by, at, comment (a column not named reads null). The table and its columns are found in the
    /// EF model (the table name and the column names EF maps), never taken as free text; a table or column EF does not map is the problem, and there is no select.
    /// </summary>
    public static (string? Sql, string? Problem) HistorySelect(IModel model, EntityHistoryMap map)
    {
        var type = model.GetEntityTypes().FirstOrDefault(t => string.Equals(t.GetTableName(), map.Table, StringComparison.Ordinal));
        if (type is null) return (null, $"legacy.histories: '{map.Table}' is not a table of the EF model.");
        var store = StoreObjectIdentifier.Table(map.Table, type.GetSchema());
        var columns = type.GetProperties().Select(p => p.GetColumnName(store)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var missing = new[] { map.Key, map.From, map.To, map.By, map.At, map.Comment }.OfType<string>().Where(c => !columns.Contains(c)).ToList();
        if (missing.Count > 0) return (null, $"legacy.histories: {map.Table} has no column {string.Join(", ", missing.Select(c => "'" + c + "'"))}.");
        static string Col(string? c) => c is null ? "NULL" : "[" + c + "]";
        return ($"SELECT {Col(map.Key)}, {Col(map.From)}, {Col(map.To)}, {Col(map.By)}, {Col(map.At)}, {Col(map.Comment)} FROM [{type.GetSchema() ?? "dbo"}].[{map.Table}]", null);
    }

    /// <summary>A stored time as UTC: a value read from SQL Server (no kind) is the server's local time, as the services wrote it (<c>DateTime.Now</c>); the model history shows UTC.</summary>
    private static DateTime Time(object? raw) => raw switch
    {
        DateTime { Kind: DateTimeKind.Utc } d => d,
        DateTime d => DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime(),
        DateTimeOffset o => o.UtcDateTime,
        null => DateTime.MinValue,
        _ => Time(Convert.ToDateTime(raw, CultureInfo.InvariantCulture)),
    };
}

/// <summary>
/// SCRUM-1300 (E2-IC1b): the keyed check of a model flow's EF <c>legacy</c> block (one with <c>entity</c>), run on validate and publish with the other checks of kind <c>workflow</c>. A block
/// without <c>entity</c> is C2's (its four ends), except one with <c>businessObjectType</c>, which needs <c>entity</c> and is refused here. The flow's own statuses are those of its payload.
/// </summary>
public sealed class EntityFlowCheck : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Workflow;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return Task.FromResult<IReadOnlyList<DefinitionFieldError>>([]); }
        if (root?["legacy"] is not JsonObject legacy || !SlugWorkflowShape.IsSlugShape(root)) return Task.FromResult<IReadOnlyList<DefinitionFieldError>>([]);
        var statuses = (root["statuses"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => s["slug"] is JsonValue v && v.TryGetValue<string>(out var slug) ? slug : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return Task.FromResult(EntityFlowCutover.Check(legacy, statuses));
    }
}
