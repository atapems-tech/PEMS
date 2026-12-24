using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P21): who a notify effect tells. The old effect { "kind": "notify", "roles": [...], "text": {...} } is unchanged; with "to" it reads
//   { "kind": "notify",
//     "to": [ { "employee": "assigned-to" },                                                                  the user of the employee a field of the record holds
//             { "candidates": true },                                                                       the users of the selected candidates of the record's open task (SCRUM-1069)
//             { "members": { "model": "example.watcher", "match": { "task": "id" }, "employee": "employee" } },  the users of the employees the rows of a list model hold for this record
//             { "members": { "model": "example.step", "match": { "task": "id" }, "user": "approver", "where": { "status": "Pending" }, "first": { "order": "step-order" } } },   user: the member's
//                                                                                                           field holds a user id; first: only the first member row in that order (SCRUM-1080)
//             { "permission": "Example.Approve" },                                                          every active user whose role holds the permission (SCRUM-1080)
//             { "firstOf": [ target, target ] },                                                            the first of the targets that names anybody (SCRUM-1080)
//             { "roles": ["X"] },                                                                             every user of the roles
//             { "department": "HSE" }, { "discipline": "HSE" } ],                                              every active user whose employee is in the department of that name / has the discipline of that code (SCRUM-1250 wave 3)
//     "about": "letter",                                a lookup of the record: title, text and link are filled from the record it points to, and the notification is linked to that one (SCRUM-1080)
//     "exceptActor": true,                              the user who did the action is left out
//     "when": "values['assigned-to'] != row['assigned-to']",   over row (the record before the write; empty on create) and values (the record after it)
//     "title": { "fa": "...", "en": "..." }, "text": { ... }, "link": "/m/example.item/{id}" }
// The targets are united, only active users are told, at most ModelFlows.MaxNotified. title, text and link take {id} and {field} of the record.
// The same effect runs in a flow transition's effects and in the "after" list of record.create, record.update and record.save (inside the write's transaction).

public static class RecordNotify
{
    public const int MaxTargets = 6;
    public static readonly IReadOnlyCollection<string> Roots = ["row", "values"];
    public static readonly CatalogInputs Properties = CatalogInputs.Of("notify.extended");

    /// <summary>Whether the effect uses the inputs of this part (else it is the old roles effect).</summary>
    public static bool IsExtended(JsonObject? effect) => effect is not null && Properties.Any(p => effect[p] is not null);

    /// <summary>The definition check of the inputs of a notify effect at <paramref name="at"/>.</summary>
    public static void Check(JsonObject effect, string at, List<DefinitionFieldError> errors)
    {
        if (effect["to"] is { } to)
        {
            if (to is not JsonArray list || list.Count is 0 or > MaxTargets) errors.Add(new(at + "/to", "wrong-type", "Def_Err_Type", $"to is a list of 1 to {MaxTargets} targets: {{ employee: field }}, {{ members: {{ model, match, employee, where }} }} or {{ roles: [...] }}."));
            else for (var i = 0; i < list.Count; i++)
            {
                var ok = Target(list[i], true);
                static bool Target(JsonNode? node, bool choice) => node is JsonObject { Count: 1 } target && target.First() switch
                {
                    { Key: "firstOf", Value: JsonArray { Count: >= 2 and <= 4 } options } => choice && options.All(o => Target(o, false)),   // SCRUM-1080
                    { Key: "permission", Value: var right } => EntityJson.Str(right)?.Split('.') is [{ Length: > 0 }, { Length: > 0 }],   // SCRUM-1080
                    { Key: "employee" or "user", Value: var field } => RecordSql.IsName(EntityJson.Str(field)),   // SCRUM-1080: user, a field that holds a user id
                    { Key: "roles", Value: JsonArray { Count: > 0 } roles } => roles.All(r => EntityJson.Str(r) is { Length: > 0 }),
                    { Key: "candidates", Value: JsonValue on } => on.TryGetValue<bool>(out var yes) && yes,   // SCRUM-1069
                    { Key: "department" or "discipline", Value: var named } => EntityJson.Str(named) is { Length: > 0 and <= 100 },
                    { Key: "members", Value: JsonObject m } => RecordSql.IsTypeKey(EntityJson.Str(m["model"])) && (m["employee"] is null) != (m["user"] is null) && RecordSql.IsName(EntityJson.Str(m["employee"] ?? m["user"]))
                        && (m["first"] is null || m["first"] is JsonObject order && RecordSql.IsName(EntityJson.Str(order["order"])) && order.All(x => x.Key is "order" or "desc"))
                        && m["match"] is JsonObject { Count: > 0 } match && match.All(x => RecordSql.IsName(x.Key) && RecordSql.IsName(EntityJson.Str(x.Value)))
                        && (m["where"] is null || RecordFilter.IsWhere(m["where"])) && m.All(x => x.Key is "model" or "match" or "employee" or "user" or "where" or "first"),
                    _ => false,
                };
                if (!ok) errors.Add(new($"{at}/to/{i}", "wrong-type", "Def_Err_Type", "A target is { employee: field }, { user: field }, { candidates: true }, { members: { model, match, employee or user, where, first } }, { permission: name }, { firstOf: [targets] }, { roles: [...] }, { department: name } or { discipline: code }."));
            }
        }
        if (effect["exceptActor"] is { } ea && !(ea is JsonValue eav && eav.TryGetValue<bool>(out _))) errors.Add(new(at + "/exceptActor", "wrong-type", "Def_Err_Type", "exceptActor is true or false."));
        if (effect["when"] is { } when)
        {
            if (EntityJson.Str(when) is not { Length: > 0 and <= 2000 } expression) errors.Add(new(at + "/when", "wrong-type", "Def_Err_Type", "when is an expression over row and values."));
            else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, Roots)) errors.Add(new(at + "/when", error!.Code, "Def_Err_Expression", error.Message));
        }
        if (effect["about"] is { } about && !RecordSql.IsName(EntityJson.Str(about))) errors.Add(new(at + "/about", "invalid-name", "Def_Err_Key", "about is a lookup field of the record: the notification is about the record it points to."));   // SCRUM-1080
        if (effect["title"] is { } title) DataSourceDefinitionKind.CheckLabel(title, at + "/title", errors);
        if (effect["link"] is { } link && (EntityJson.Str(link) is not { } path || !path.StartsWith('/') || path.StartsWith("//"))) errors.Add(new(at + "/link", "invalid-redirect", "Def_Err_Redirect", "link is a path of this site (it takes {id} and {field})."));
    }

    /// <summary>Whether the effect's <c>when</c> holds (no when: yes; a when that cannot be worked out: no).</summary>
    public static bool Holds(JsonObject effect, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> after, DateTime now)
    {
        if (EntityJson.Str(effect["when"]) is not { } when) return true;
        static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?>? row) => (row ?? new Dictionary<string, object?>()).ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);
        try { return ExpressionCompiler.Compile(when, Roots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = Shown(before), ["values"] = Shown(after) }, now)); }
        catch (ExpressionException) { return false; }
    }

    /// <summary>A text of the effect with <c>{id}</c> and <c>{field}</c> of the record filled in.</summary>
    public static string Fill(string template, int id, IReadOnlyDictionary<string, object?> record, bool escape = false)
    {
        string Of(object? value) { var text = value is DateTime { TimeOfDay.Ticks: 0 } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : EntityJson.Show(RecordValues.Shown(value)) ?? "";   // SCRUM-1080: a day without its midnight
            return escape ? Uri.EscapeDataString(text) : text; }
        template = template.Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        foreach (var (name, value) in record) if (template.Contains('{')) template = template.Replace("{" + name + "}", Of(value), StringComparison.Ordinal);
        return template;
    }

    /// <summary>The employee ids the record's own fields name (the <c>employee</c> targets).</summary>
    public static IReadOnlyList<int> Employees(JsonObject effect, IReadOnlyDictionary<string, object?> record)
        => (effect["to"] as JsonArray ?? []).OfType<JsonObject>().Select(t => EntityJson.Str(t["employee"])).OfType<string>().Select(f => RecordLookups.Id(record.GetValueOrDefault(f))).OfType<int>().Distinct().ToList();

    /// <summary>SCRUM-1080: the user ids the record's own fields name (the <c>user</c> targets).</summary>
    public static IReadOnlyList<int> UserIds(JsonObject effect, IReadOnlyDictionary<string, object?> record)
        => (effect["to"] as JsonArray ?? []).OfType<JsonObject>().Select(t => EntityJson.Str(t["user"])).OfType<string>().Select(f => RecordLookups.Id(record.GetValueOrDefault(f))).OfType<int>().Distinct().ToList();

    /// <summary>The read of the employees a <c>members</c> target names for the record: the member rows that match the record's values and hold the where; null when it is not set up or a matched value is empty.</summary>
    public static (string Sql, List<object?> Parameters)? MembersSql(RecordType member, JsonObject target, int id, IReadOnlyDictionary<string, object?> record)
    {
        if (member.Field(EntityJson.Str(target["employee"] ?? target["user"])) is not { } employee) return null;   // SCRUM-1080: a user id too
        var parameters = new List<object?>();
        var filter = new RecordFilter(member, parameters);
        foreach (var (memberField, own) in target["match"] as JsonObject ?? [])
        {
            if (RecordFields.Of(member, memberField) is null) return null;
            var value = EntityJson.Str(own) == "id" ? id : RecordValues.Shown(record.GetValueOrDefault(EntityJson.Str(own) ?? ""));
            if (value is null or "") return null;
            filter.Add($"{RecordSql.Column(member, memberField)} = {filter.Param(value)}");
        }
        filter.Fixed(target["where"] as JsonObject, null);
        if (target["first"] is JsonObject first)   // SCRUM-1080
        {
            if (member.Field(EntityJson.Str(first["order"])) is not { } by) return null;
            var down = first["desc"] is JsonValue d && d.TryGetValue<bool>(out var yes) && yes;
            return ($"SELECT TOP (1) {RecordSql.Column(member, employee.Name)} FROM {RecordSql.Quoted(member.Key)}{filter.Sql} ORDER BY {RecordSql.Column(member, by.Name)}{(down ? " DESC" : "")}, {RecordSql.Sys(member, "id")};", parameters);
        }
        return ($"SELECT DISTINCT {RecordSql.Column(member, employee.Name)} FROM {RecordSql.Quoted(member.Key)}{filter.Sql};", parameters);
    }

    /// <summary>SCRUM-1250 (Tasks): a list of 1 to 5 related types of notifications.</summary>
    public static bool CheckTypes(JsonNode? types) => types is JsonArray { Count: > 0 and <= 5 } list && list.All(t => EntityJson.Str(t) is { Length: > 0 and <= 60 });

    /// <summary>SCRUM-1250 (Tasks): marks the notifications of every user that are linked to the record (each related type, its id) as resolved.</summary>
    internal static async Task ResolveAsync(IServiceProvider services, int id, IEnumerable<string> relatedTypes)
    {
        var notifications = services.GetRequiredService<INotificationService>();
        foreach (var related in relatedTypes) await notifications.ResolveRelatedAsync(null, related, id);
    }

    /// <summary>The users told: the found ones without doubles, without the actor when the effect says so, at most <paramref name="max"/>.</summary>
    public static IReadOnlyList<int> Pick(IEnumerable<(int Id, string? UserName)> users, string? actor, bool exceptActor, int max)
        => users.Where(u => !exceptActor || !string.Equals(u.UserName, actor, StringComparison.OrdinalIgnoreCase)).Select(u => u.Id).Distinct().Take(max).ToList();

    /// <summary>SCRUM-1080: the active users the <paramref name="targets"/> of the record name (and those of <paramref name="roles"/>); a user may be named twice.</summary>
    internal static async Task<List<(int Id, string? UserName)>> FindAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> after,
        IEnumerable<JsonObject> targets, CancellationToken ct, IEnumerable<string>? roles = null)
    {
        var all = targets.ToList();
        var to = new JsonObject { ["to"] = new JsonArray(all.Select(t => (JsonNode)t.DeepClone()).ToArray()) };
        var found = new List<(int Id, string? UserName)>();
        var employees = Employees(to, after).ToList();
        var userIds = UserIds(to, after).ToList();
        var roleNames = (roles ?? []).ToList();
        var departments = new List<string>();
        var disciplines = new List<string>();
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var target in all)
        {
            if (target["firstOf"] is JsonArray options)   // SCRUM-1080: the first target that names anybody
            {
                foreach (var option in options.OfType<JsonObject>())
                    if (await FindAsync(services, db, type, id, after, [option], ct) is { Count: > 0 } chosen) { found.AddRange(chosen); break; }
                continue;
            }
            if (EntityJson.Str(target["permission"]) is { } right)   // SCRUM-1080
                found.AddRange((await db.Users.Where(u => u.IsActive && db.UserRoles.Any(ur => ur.UserId == u.Id && db.RolePermissionGrants.Any(g => g.IsActive && g.RoleId == ur.RoleId && db.Permissions.Any(p => p.PermissionId == g.PermissionId && p.IsActive && p.Name == right))))
                    .Select(u => new { u.Id, u.UserName }).Take(ModelFlows.MaxNotified).ToListAsync(ct)).Select(u => (u.Id, u.UserName)));
            roleNames.AddRange(EntityJson.Names(target["roles"]));
            // SCRUM-1069: the selected candidates of the record's open task (who may act on the status it is in)
            if (target["candidates"] is not null) employees.AddRange((await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Candidates.Where(c => c.Selected).Select(c => c.Employee) ?? []);
            if (EntityJson.Str(target["department"]) is { } department) departments.Add(department);
            if (EntityJson.Str(target["discipline"]) is { } discipline) disciplines.Add(discipline);
            if (target["members"] is not JsonObject members || await registry.GetAsync(EntityJson.Str(members["model"]), ct) is not { } member || MembersSql(member, members, id, after) is not { } read) continue;
            foreach (var row in await RecordDb.RowsAsync(db, read.Sql, read.Parameters, ["employee"], ct))
                if (RecordLookups.Id(row["employee"]) is { } memberId) (members["user"] is null ? employees : userIds).Add(memberId);
        }
        if (employees.Count > 0)
            found.AddRange((await db.Users.Where(u => u.IsActive && u.EmployeeId != null && employees.Contains(u.EmployeeId.Value)).Select(u => new { u.Id, u.UserName }).ToListAsync(ct)).Select(u => (u.Id, u.UserName)));
        if (userIds.Count > 0)   // SCRUM-1080
            found.AddRange((await db.Users.Where(u => u.IsActive && userIds.Contains(u.Id)).Select(u => new { u.Id, u.UserName }).ToListAsync(ct)).Select(u => (u.Id, u.UserName)));
        if (departments.Count > 0 || disciplines.Count > 0)   // SCRUM-1250 (wave 3): the users of the employees of a department (by name) or a discipline (by code)
            found.AddRange((await (from u in db.Users
                                   join e in db.Employees on u.EmployeeId equals (int?)e.EmployeeId
                                   where u.IsActive && e.IsActive && ((e.Department != null && departments.Contains(e.Department.Name)) || (e.Discipline != null && disciplines.Contains(e.Discipline.Code)))
                                   select new { u.Id, u.UserName }).Distinct().Take(ModelFlows.MaxNotified).ToListAsync(ct)).Select(u => (u.Id, u.UserName)));
        if (roleNames.Count > 0)
            found.AddRange((await (from ur in db.UserRoles
                                   join r in db.Roles on ur.RoleId equals r.Id
                                   join u in db.Users on ur.UserId equals u.Id
                                   where roleNames.Contains(r.Name!) && u.IsActive
                                   select new { u.Id, u.UserName }).Distinct().Take(ModelFlows.MaxNotified).ToListAsync(ct)).Select(u => (u.Id, u.UserName)));
        return found;
    }

    /// <summary>Tells the targets of <paramref name="effect"/> about the record <paramref name="id"/>. <paramref name="defaultTitle"/> is the title when the effect names none.</summary>
    internal static async Task SendAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> after,
        JsonObject effect, string defaultTitle, ActionInvocation invocation, CancellationToken ct)
    {
        if (!Holds(effect, before, after, DateTime.Now)) return;
        var found = await FindAsync(services, db, type, id, after, (effect["to"] as JsonArray ?? []).OfType<JsonObject>(), ct, EntityJson.Names(effect["roles"]));   // roles: the old input, united with "to"
        var exceptActor = effect["exceptActor"] is JsonValue ea && ea.TryGetValue<bool>(out var except) && except;
        var users = Pick(found, invocation.UserName, exceptActor, ModelFlows.MaxNotified);
        if (users.Count == 0) return;
        if (EntityJson.Str(effect["about"]) is { } about)   // SCRUM-1080: the notification is about the record a lookup points to (its texts, link, kind and id)
        {
            if (type.Field(about)?.Target is not { } aboutKey || RecordLookups.Id(after.GetValueOrDefault(about)) is not { } aboutId
                || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(aboutKey, ct) is not { } aboutType || await RecordFields.RowAsync(db, aboutType, aboutId, ct) is not { } aboutRow) return;
            (type, id, after) = (aboutType, aboutId, aboutRow);
        }

        var fa = invocation.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        string? Text(JsonNode? node) => node is JsonObject o ? EntityJson.Str(o[fa ? "fa" : "en"]) ?? EntityJson.Str(o[fa ? "en" : "fa"]) : null;
        // SCRUM-1080: {actor} is the full name of who did it (the user name when there is none), unless the record has a field of that name
        if (new[] { Text(effect["title"]), Text(effect["text"]) }.Any(x => x?.Contains("{actor}", StringComparison.Ordinal) == true) && !after.ContainsKey("actor"))
        {
            var actor = await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => u.FullName).FirstOrDefaultAsync(ct);
            after = new Dictionary<string, object?>(after, StringComparer.Ordinal) { ["actor"] = string.IsNullOrWhiteSpace(actor) ? invocation.UserName : actor };
        }
        var title = Text(effect["title"]) is { } t ? Fill(t, id, after) : defaultTitle;
        var message = Text(effect["text"]) is { } m ? Fill(m, id, after) : fa ? $"رکورد {id} از {type.Key}: {title}" : $"{type.Key} record {id}: {title}";
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var link = EntityJson.Str(effect["link"]) is { } l ? Fill(l, id, after, escape: true) : type.DetailOf(id) ?? $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}";
        var notifications = services.GetRequiredService<INotificationService>();
        foreach (var user in users) await notifications.CreateAsync(user, title, message, link, "model:" + type.Key, id);
    }
}

/// <summary>
/// SCRUM-1250 (wave 2, P21): the <c>"after"</c> list of record.create, record.update and record.save: effects that run after the write, in its transaction. The one kind is
/// <c>notify</c> (<see cref="RecordNotify"/>), with a <c>title</c> of its own (an action has no transition title).
/// </summary>
public static class RecordEffects
{
    public const int MaxAfter = 5;

    public static bool Has(JsonObject? parameters) => parameters?["after"] is JsonArray { Count: > 0 };

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["after"] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxAfter) { errors.Add(new("/after", "wrong-type", "Def_Err_Type", $"after is a list of 1 to {MaxAfter} effects.")); return; }
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"/after/{i}";
            if (list[i] is not JsonObject effect || EntityJson.Str(effect["kind"]) != "notify") { errors.Add(new(at + "/kind", "unknown-kind", "Def_Err_Type", "An effect after a record action is { kind: \"notify\", to, title, text, link, exceptActor, when }.")); continue; }
            foreach (var p in effect) if (!CatalogInputs.Of("effect.notify").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a notify effect."));
            if (effect["to"] is null && effect["roles"] is null) errors.Add(new(at + "/to", "required", "Def_Err_Required", "A notify effect names who it tells (to)."));
            if (effect["title"] is null) errors.Add(new(at + "/title", "required", "Def_Err_Required", "A notify effect after a record action has a title in fa and en."));
            if (effect["text"] is { } text) DataSourceDefinitionKind.CheckLabel(text, at + "/text", errors);
            RecordNotify.Check(effect, at, errors);
        }
    }

    /// <summary>Runs the effects after a write of the record <paramref name="id"/> (<paramref name="before"/>: the stored row before it, null on create). Never refuses (null).</summary>
    internal static async Task<ActionOutcome?> AfterAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, int id, IReadOnlyDictionary<string, object?>? before,
        IReadOnlyDictionary<string, object?> after, ActionInvocation invocation, CancellationToken ct)
    {
        if (!Has(parameters) || id <= 0) return null;
        foreach (var effect in ((JsonArray)parameters!["after"]!).OfType<JsonObject>())
            await RecordNotify.SendAsync(services, db, type, id, before, after, effect, type.Key, invocation, ct);
        return null;
    }
}
