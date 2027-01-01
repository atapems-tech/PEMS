using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

// Who a notify effect tells.

public static class RecordNotify
{
    public const int MaxTargets = 6;
    public static readonly IReadOnlyCollection<string> Roots = ["row", "values"];
    public static readonly CatalogInputs Properties = CatalogInputs.Of("notify.extended");

    /// <summary>Whether the effect uses the inputs of this part (else it is the old roles effect).</summary>
    public static bool IsExtended(JsonObject? effect) => effect is not null && Properties.Any(p => effect[p] is not null);

    public static void Check(JsonObject effect, string at, List<DefinitionFieldError> errors)
    {
        if (effect["to"] is { } to)
        {
            if (to is not JsonArray list || list.Count is 0 or > MaxTargets)
                errors.WrongType(at + "/to", $"to is a list of 1 to {MaxTargets} targets: {{ employee: field }}, {{ members: {{ model, match, employee, where "
                    + $"}} }} or {{ roles: [...] }}.");
            else for (var i = 0; i < list.Count; i++)
                if (!Target(list[i], true))
                    errors.WrongType($"{at}/to/{i}",
                        "A target is { employee: field }, { user: field }, { candidates: true }, { members: { model, match, employee or user, where, first } "
                        + "}, { permission: name }, { firstOf: [targets] }, { roles: [...] }, { department: name } or { discipline: code }.");
        }
        errors.Expect(effect["exceptActor"], IsYesNo, at + "/exceptActor", "exceptActor is true or false.");
        if (effect["when"] is { } when)
        {
            errors.ExpectExpression(when, Roots, at + "/when", "when is an expression over row and values.");
        }
        if (effect["about"] is { } about && !RecordSql.IsName(Str(about)))
            errors.InvalidName(at + "/about", "about is a lookup field of the record: the notification is about the record it points to.");
        if (effect["title"] is { } title) DataSourceDefinitionPart.CheckLabel(title, at + "/title", errors);
        if (effect["link"] is { } link && !IsLocalPath(link))
            errors.Add(new(at + "/link", "invalid-redirect", "Def_Err_Redirect", "link is a path of this site (it takes {id} and {field})."));
    }

    private static bool Target(JsonNode? node, bool choice) => node is JsonObject { Count: 1 } target && target.First() switch
    {
        { Key: "firstOf", Value: JsonArray { Count: >= 2 and <= 4 } options } => choice && options.All(o => Target(o, false)),
        { Key: "permission", Value: var right } => Str(right)?.Split('.') is [{ Length: > 0 }, { Length: > 0 }],
        { Key: "employee" or "user", Value: var field } => RecordSql.IsName(Str(field)),   // user, a field that holds a user id
        { Key: "roles", Value: JsonArray { Count: > 0 } roles } => roles.All(r => Str(r) is { Length: > 0 }),
        { Key: "candidates", Value: JsonValue on } => On(on),
        { Key: "department" or "discipline", Value: var named } => Str(named) is { Length: > 0 and <= 100 },
        { Key: "members", Value: JsonObject m } => RecordSql.IsTypeKey(Str(m["model"])) && (m["employee"] is null) != (m["user"] is null)
            && RecordSql.IsName(Str(m["employee"] ?? m["user"]))
            && (m["first"] is null || m["first"] is JsonObject order && RecordSql.IsName(Str(order["order"])) && order.All(x => x.Key is "order" or "desc"))
            && m["match"] is JsonObject { Count: > 0 } match && match.All(x => RecordSql.IsName(x.Key) && RecordSql.IsName(Str(x.Value)))
            && (m["where"] is null || RecordFilter.IsWhere(m["where"]))
                && m.All(x => x.Key is "model" or "match" or "employee" or "user" or "where" or "first"),
        _ => false,
    };

    /// <summary>Whether the effect's <c>when</c> holds (no when: yes; A when that cannot be worked out throws).</summary>
    public static bool Holds(JsonObject effect, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> after, DateTime now)
    {
        if (Str(effect["when"]) is not { } when) return true;
        return ExpressionCompiler.Compile(when, Roots)
            .EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = RecordPosting.Shown(before),
            ["values"] = RecordPosting.Shown(after) }, now));
    }

    /// <summary>A text of the effect with <c>{id}</c> and <c>{field}</c> of the record filled in.</summary>
    public static string Fill(string template, int id, IReadOnlyDictionary<string, object?> record, bool escape = false)
    {
        // a day without its midnight
        string Of(object? value) { var text = value is DateTime { TimeOfDay.Ticks: 0 } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : EntityJson.Show(RecordValues.Shown(value)) ?? "";
            return escape ? Uri.EscapeDataString(text) : text; }
        template = template.Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        foreach (var (name, value) in record) if (template.Contains('{')) template = template.Replace("{" + name + "}", Of(value), StringComparison.Ordinal);
        return template;
    }

    /// <summary>The employee ids the record's own fields name (the <c>employee</c> targets).</summary>
    public static IReadOnlyList<int> Employees(JsonObject effect, IReadOnlyDictionary<string, object?> record)
        => (effect["to"] as JsonArray ?? []).OfType<JsonObject>().Select(t => Str(t["employee"])).OfType<string>()
            .Select(f => RecordLookups.Id(record.GetValueOrDefault(f))).OfType<int>().Distinct().ToList();

    public static IReadOnlyList<int> UserIds(JsonObject effect, IReadOnlyDictionary<string, object?> record)
        => (effect["to"] as JsonArray ?? []).OfType<JsonObject>().Select(t => Str(t["user"])).OfType<string>()
            .Select(f => RecordLookups.Id(record.GetValueOrDefault(f))).OfType<int>().Distinct().ToList();

    /// <summary>The read of the employees a <c>members</c> target names for the record: the member rows that match the record's values and hold the where; null
    /// when it is not set up or a matched value is empty.</summary>
    public static (string Sql, List<object?> Parameters)? MembersSql(RecordModel member, JsonObject target, int id, IReadOnlyDictionary<string, object?> record)
    {
        if (member.Field(Str(target["employee"] ?? target["user"])) is not { } employee) return null;   // a user id too
        var parameters = new List<object?>();
        var filter = new RecordFilter(member, parameters);
        foreach (var (memberField, own) in target["match"] as JsonObject ?? [])
        {
            if (RecordFields.Of(member, memberField) is null) return null;
            var value = Str(own) == "id" ? id : RecordValues.Shown(record.GetValueOrDefault(Str(own) ?? ""));
            if (value is null or "") return null;
            filter.Add($"{RecordSql.Column(member, memberField)} = {filter.Param(value)}");
        }
        filter.Fixed(target["where"] as JsonObject, null);
        if (target["first"] is JsonObject first)
        {
            if (member.Field(Str(first["order"])) is not { } by) return null;
            var down = On(first["desc"]);
            return ($"SELECT TOP (1) {RecordSql.Column(member, employee.Name)} FROM {RecordSql.Quoted(member.Key)}{filter.Sql} ORDER BY "
                + $"{RecordSql.Column(member, by.Name)}{(down ? " DESC" : "")}, {RecordSql.Column(member, "id")};", parameters);
        }
        return ($"SELECT DISTINCT {RecordSql.Column(member, employee.Name)} FROM {RecordSql.Quoted(member.Key)}{filter.Sql};", parameters);
    }

    public static bool CheckTypes(JsonNode? types) => types is JsonArray { Count: > 0 and <= 5 } list && list.All(t => Str(t) is { Length: > 0 and <= 60 });

    /// <summary>Marks the notifications of every user that are linked to the record (each related type, its id) as resolved.</summary>
    internal static async Task ResolveAsync(IServiceProvider services, int id, IEnumerable<string> relatedTypes)
    {
        var notifications = services.GetRequiredService<INotificationService>();
        foreach (var related in relatedTypes) await notifications.ResolveRelatedAsync(null, related, id);
    }

    /// <summary>The users told: the found ones without doubles, without the actor when the effect says so.</summary>
    public static IReadOnlyList<int> Pick(IEnumerable<(int Id, string? UserName)> users, string? actor, bool exceptActor)
        => users.Where(u => !exceptActor || !string.Equals(u.UserName, actor, StringComparison.OrdinalIgnoreCase)).Select(u => u.Id).Distinct().ToList();

    private static async Task<List<(int Id, string? UserName)>> ReadAsync(IQueryable<ApplicationUser> users, CancellationToken ct)
        => (await users.Where(u => u.IsActive).Select(u => new { u.Id, u.UserName }).ToListAsync(ct)).Select(u => (u.Id, u.UserName)).ToList();

    /// <summary>The active users in any of the <paramref name="roles"/>, each once.</summary>
    internal static Task<List<(int Id, string? UserName)>> InRolesAsync(PEMSDbContext db, IEnumerable<string> roles, CancellationToken ct)
    {
        var names = roles.ToList();
        return ReadAsync(db.Users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && names.Contains(r.Name!)))), ct);
    }

    /// <summary>The active users the <paramref name="targets"/> of the record name (and those of <paramref name="roles"/>); a user may be named
    /// twice.</summary>
    internal static async Task<List<(int Id, string? UserName)>> FindAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        IReadOnlyDictionary<string, object?> after,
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
        var registry = services.GetRequiredService<RecordModelRegistry>();
        foreach (var target in all)
        {
            if (target["firstOf"] is JsonArray options)   // the first target that names anybody
            {
                foreach (var option in options.OfType<JsonObject>())
                    if (await FindAsync(services, db, type, id, after, [option], ct) is { Count: > 0 } chosen) { found.AddRange(chosen); break; }
                continue;
            }
            if (Str(target["permission"]) is { } right)
            {
                var holders = AccessRule.Holders(db, right);
                found.AddRange(await ReadAsync(db.Users.Where(u => holders.Contains(u.Id)), ct));
            }
            roleNames.AddRange(EntityJson.Names(target["roles"]));
            // the selected candidates of the record's open task (who may act on the status it is in)
            if (target["candidates"] is not null)
                employees.AddRange((await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Candidates.Where(c => c.Selected).Select(c => c.Employee) ?? []);
            if (Str(target["department"]) is { } department) departments.Add(department);
            if (Str(target["discipline"]) is { } discipline) disciplines.Add(discipline);
            if (target["members"] is not JsonObject members || await registry.GetAsync(Str(members["model"]), ct) is not { } member
                || MembersSql(member, members, id, after) is not { } read) continue;
            foreach (var row in await RecordDb.RowsAsync(db, read.Sql, read.Parameters, ["employee"], ct))
                if (RecordLookups.Id(row["employee"]) is { } memberId) (members["user"] is null ? employees : userIds).Add(memberId);
        }
        if (employees.Count > 0) found.AddRange(await ReadAsync(db.Users.Where(u => u.EmployeeId != null && employees.Contains(u.EmployeeId.Value)), ct));
        if (userIds.Count > 0) found.AddRange(await ReadAsync(db.Users.Where(u => userIds.Contains(u.Id)), ct));
        // the users of the employees of a department (by name) or a discipline (by code)
        if (departments.Count > 0 || disciplines.Count > 0)
            found.AddRange(await ReadAsync(db.Users.Where(u => db.Employees.Any(e => u.EmployeeId == e.EmployeeId && e.IsActive
                && ((e.Department != null && departments.Contains(e.Department.Name)) || (e.Discipline != null && disciplines.Contains(e.Discipline.Code))))),
                    ct));
        if (roleNames.Count > 0) found.AddRange(await InRolesAsync(db, roleNames, ct));
        return found;
    }

    /// <summary>Tells the targets of <paramref name="effect"/> about the record <paramref name="id"/>. A refusal when its condition cannot be worked out, else
    /// null.</summary>
    public static async Task<ActionOutcome?> SendAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> after,
        JsonObject effect, Func<string, string> defaultTitle, ActionInvocation invocation, CancellationToken ct)
    {
        try { if (!Holds(effect, before, after, Clock.Now)) return null; }
        catch (ExpressionException e) { return BrokenConditions.Refused(services, e, $"a notification of {type.Key}", id); }
        // roles: the old input, united with "to"
        var found = await FindAsync(services, db, type, id, after, (effect["to"] as JsonArray ?? []).OfType<JsonObject>(), ct,
            EntityJson.Names(effect["roles"]));
        var exceptActor = On(effect["exceptActor"]);
        var users = Pick(found, invocation.UserName, exceptActor);
        if (users.Count == 0) return null;
        // the notification is about the record a lookup points to (its texts, link, kind and id)
        if (Str(effect["about"]) is { } about)
        {
            if (type.Field(about)?.Target is not { } aboutKey || RecordLookups.Id(after.GetValueOrDefault(about)) is not { } aboutId
                || await services.GetRequiredService<RecordModelRegistry>().GetAsync(aboutKey, ct) is not { } aboutType
                    || await RecordFields.RowAsync(db, aboutType, aboutId, ct) is not { } aboutRow) return null;
            (type, id, after) = (aboutType, aboutId, aboutRow);
        }

        // {actor} is the full name of who did it (the user name when there is none), unless the record has a field of that name
        if (new[] { effect["title"], effect["text"] }.Any(x => x?.ToJsonString().Contains("{actor}", StringComparison.Ordinal) == true)
            && !after.ContainsKey("actor"))
        {
            var actor = await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => u.FullName).FirstOrDefaultAsync(ct);
            after = new Dictionary<string, object?>(after, StringComparer.Ordinal) { ["actor"] = string.IsNullOrWhiteSpace(actor) ? invocation.UserName
                : actor };
        }
        (string, string) In(CultureInfo culture)
        {
            var title = TextIn(effect["title"], culture.Name) is { } t ? Fill(t, id, after) : defaultTitle(culture.Name);
            return (title, TextIn(effect["text"], culture.Name) is { } m ? Fill(m, id, after) : RecordIn(culture, type.Key, id, title));
        }
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        var link = Str(effect["link"]) is { } l ? Fill(l, id, after, escape: true) : type.DetailOf(id)
            ?? $"/{module}/{model}/{id.ToString(CultureInfo.InvariantCulture)}";
        var notifications = services.GetRequiredService<INotificationService>();
        await notifications.TellAsync(users, In, CultureInfo.GetCultureInfo(invocation.Culture), link, "model:" + type.Key, id);
        return null;
    }

    /// <summary>The message of a notification that writes none.</summary>
    internal static string RecordIn(CultureInfo culture, string key, int id, string title)
        => Say(culture.Name.StartsWith("fa", StringComparison.OrdinalIgnoreCase), "notification.record", key, id, title);
}

/// <summary>The <c>"after"</c> list of record.create, record.update and record.save: effects that run after the write, in its transaction.</summary>
public static class RecordEffects
{
    public const int MaxAfter = 5;

    public static bool Has(JsonObject? parameters) => parameters?["after"] is JsonArray { Count: > 0 };

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["after"] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxAfter) { errors.WrongType("/after", $"after is a list of 1 to {MaxAfter} effects."); return; }
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"/after/{i}";
            if (list[i] is not JsonObject effect || Str(effect["kind"]) != "notify")
                { errors.Add(new(at + "/kind", "unknown-kind", "Def_Err_Type", "An effect after a record action is { kind: \"notify\", to, title, text, link, "
                    + "exceptActor, when }.")); continue; }
            errors.ExpectOnly(effect, CatalogInputs.Of("effect.notify"), at, "a property of a notify effect");
            if (effect["to"] is null && effect["roles"] is null) errors.Required(at + "/to", "A notify effect names who it tells (to).");
            if (effect["title"] is null) errors.Required(at + "/title", "A notify effect after a record action has a title in fa and en.");
            if (effect["text"] is { } text) DataSourceDefinitionPart.CheckLabel(text, at + "/text", errors);
            RecordNotify.Check(effect, at, errors);
        }
    }

    /// <summary>Runs the effects after a write of the record <paramref name="id"/> (<paramref name="before"/>: the stored row before it, null on create); the
    /// refusal of the first that cannot run, else null.</summary>
    internal static async Task<ActionOutcome?> AfterAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject? parameters, int id,
        IReadOnlyDictionary<string, object?>? before,
        IReadOnlyDictionary<string, object?> after, ActionInvocation invocation, CancellationToken ct)
    {
        if (!Has(parameters) || id <= 0) return null;
        foreach (var effect in ((JsonArray)parameters!["after"]!).OfType<JsonObject>())
            if (await RecordNotify.SendAsync(services, db, type, id, before, after, effect, _ => type.Key, invocation, ct) is { } refused) return refused;
        return null;
    }
}
