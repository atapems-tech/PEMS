using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>Where the person of the open step stands: the field <see cref="Employee"/> of the rows of <see cref="Model"/> whose field <see cref="Match"/> is
/// the record and that <see cref="Where"/> keeps.</summary>
public sealed record EntityAssigned(string Model, string Match, string Employee, JsonObject? Where);

/// <summary>
/// <c>"unstarted": { "initiator": "requester", "otherwise": "blocked", "set": { "reason": "LegacyRoute" } }</c>: a row that stands on a status with a
/// responsible but has no running instance to take a task from enters that status as a move does (its responsible is resolved, a status that is not needed is
/// skipped), with the employee in <c>initiator</c> as the one who started it. When nobody can take the step the row gets the status <c>otherwise</c> and the
/// texts (or null) of <c>set</c>.
/// <c>"assigned": { "model": "shop.order-step", "match": "order", "employee": "assigned-to", "where": { "status": "Active" } }</c>: who the open step was
/// assigned to may take it too, beside the people the rule finds, and alone when it finds nobody.
/// </summary>
public sealed record EntityUnstarted(string? Initiator, string Otherwise, IReadOnlyDictionary<string, string?> Set, EntityAssigned? Assigned = null)
{
    private const string Root = "/legacy/unstarted";
    private static readonly string[] Inputs = ["initiator", "otherwise", "set", "assigned"], AssignedInputs = ["model", "match", "employee", "where"];

    public static EntityUnstarted? Parse(JsonNode? node)
        => node is JsonObject o && Str(o["otherwise"]) is { } otherwise
            ? new EntityUnstarted(Str(o["initiator"]), otherwise,
                (o["set"] as JsonObject ?? []).ToDictionary(p => p.Key, p => Str(p.Value), StringComparer.Ordinal), AssignedOf(o["assigned"]))
            : null;

    private static EntityAssigned? AssignedOf(JsonNode? node)
        => node is JsonObject a && Str(a["model"]) is { } model && Str(a["match"]) is { } match && Str(a["employee"]) is { } employee
            ? new EntityAssigned(model, match, employee, a["where"] as JsonObject) : null;

    /// <summary>The definition check: a status of the flow in <c>otherwise</c>, optionally the field of the initiator, the texts or nulls to set, and where the
    /// assigned person stands.</summary>
    public static void Check(JsonNode? node, IReadOnlySet<string> flow, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        void Wrong(string at, string code, string key, string text) => errors.Add(new(Root + at, code, key, text));
        if (node is not JsonObject o) { Wrong("", "wrong-type", "Def_Err_Type", "legacy.unstarted is { initiator, otherwise, set, assigned }."); return; }
        foreach (var name in o.Select(p => p.Key).Except(Inputs))
            errors.Unknown(Root + "/" + JsonPointer.Escape(name), $"'{name}' is not a property of legacy.unstarted.");
        if (Str(o["otherwise"]) is not { } otherwise || !flow.Contains(otherwise))
            Wrong("/otherwise", "unknown-status", "Def_Err_UnknownStatus", "otherwise is the flow status of a row whose step nobody can take.");
        if (o["initiator"] is { } initiator && !RecordSql.IsName(Str(initiator)))
            Wrong("/initiator", "invalid-name", "Def_Err_Key", "initiator is the field that holds the employee who started the record.");
        if (o["set"] is { } set && !(set is JsonObject map && map.All(p => RecordSql.IsName(p.Key) && (p.Value is null || Str(p.Value) is not null))))
            Wrong("/set", "wrong-type", "Def_Err_Type", "set maps fields of the record to a text or null.");
        if (o["assigned"] is { } assigned && !IsAssigned(assigned))
            Wrong("/assigned", "wrong-type", "Def_Err_Type",
                "assigned is { model, match, employee, where }: the model of the steps, its field with the record, its field with the employee, and which row "
                + "is the open step.");
    }

    private static bool IsAssigned(JsonNode node)
        => node is JsonObject a && a.All(p => AssignedInputs.Contains(p.Key)) && RecordSql.IsModelKey(Str(a["model"]), out _, out _)
            && RecordSql.IsName(Str(a["match"]))
           && RecordSql.IsName(Str(a["employee"])) && (a["where"] is null || RecordWhere.IsWhere(a["where"], requireEntry: true));

    /// <summary>The row <paramref name="id"/> enters its status <paramref name="status"/> as a move does; a refusal (nobody can take the step) undoes only this
    /// row and gives it the status of <c>otherwise</c>.</summary>
    public async Task TakeUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, ModelFlow flow, int id, string status, CancellationToken ct)
    {
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row) return;
        var initiator = Initiator is { } field ? ModelFlowActors.Employee(row.GetValueOrDefault(field)) : null;
        var assigned = Assigned is { } step ? await AssignedAsync(services, db, step, id, ct) : null;   // read first: entering the status may write the step
        if (await LegacyStages.EnterAsync(services, db, type, flow, id, status, initiator, assigned, ct) is null) return;
        foreach (var (name, value) in Set.Append(KeyValuePair.Create(ModelFlow.StatusField(type)!.Name, (string?)Otherwise)))
        {
            if (RecordFields.Of(type, name) is null) continue;
            var (column, stored) = ModelAdoptions.WriteColumn(type, name, value);
            await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = @p0 WHERE {RecordSql.Column(type, "id")} = @p1;", [stored, id],
                ct);
        }
    }

    /// <summary>The active employee the open step of the record was assigned to; null when it was assigned to nobody.</summary>
    private static async Task<int?> AssignedAsync(IServiceProvider services, PEMSDbContext db, EntityAssigned step, int id, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(step.Model, ct) is not { } type) return null;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add($"{RecordSql.Column(type, step.Match)} = {filter.Param(id)}");
        filter.Fixed(step.Where, null);
        var found = await RecordDb.ScalarAsync(db,
            $"SELECT TOP (1) {RecordSql.Column(type, step.Employee)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Column(type, "id")} DESC;",
            parameters, ct);
        return ModelFlowActors.Employee(found) is { } employee && await db.Employees.AnyAsync(e => e.EmployeeId == employee && e.IsActive, ct) ? employee
            : null;
    }
}
