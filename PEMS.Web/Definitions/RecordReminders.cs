using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1210 (Robust Flexible DEC, engine extend; ADR-0017, guideline 10): a record type declares the reminders of its rows, so a module made of definitions reminds people of an overdue action,
// an expiring report or an open finding without a background service of its own:
//   "reminders": [ { "name": "overdue", "when": "values.dueOn != null and diffDays(today(), values.dueOn) > 0 and values.state != 'DONE'", "to": ["doer", "followUpOwner"],
//                    "title": { "fa": "...", "en": "Overdue action" }, "message": { "fa": "...", "en": "{code} was due on {dueOn}." }, "url": "/p/x-details?id={entryId}", "where": { "isActive": true } } ]
// SCRUM-1080: a reminder with "at" is sent once, when the time of that date-time field has come, and "stamp" is the date-time field that keeps when it was sent (only rows without a stamp are read):
//   { "name": "due", "at": "remind-at", "stamp": "notified-at", "where": { "is-done": false }, "to": ["owner"], "title": {...}, "message": { "fa": "...", "en": "{letter.subject}" }, "url": "/p/x?id={letter}" }
// These run every RecordReminders:TimedIntervalMinutes (5; 0 = off). "to" of any reminder may also name a number field that holds a user id, "when" is optional with "at", and a
// placeholder {lookup.field} reads the row a lookup of the model points to (the reminder is the system's own text to a person the record names, so the reader's rights are not asked).
// SCRUM-1080: "to" may name a lookup to a user or an employee (every active user of that employee) and a field of the row a lookup points to ("letter.registered-by"); "where" is the whole record
// where (operators, exists, $or); "when" is optional with a where; "daily" is false (only the action reminders.run sends it) or the name of an app setting that turns the daily run of it on.
// Once a day ("time": "07:30" of the reminder, else RecordReminders:RunAtLocalTime, on unless RecordReminders:Enabled is false) every active row of the type (after the fixed where) is checked with when
// (ADR-0015, root values, today() = the run day); the people of the user fields in to get an in-app notification (INotificationService), one active per row, reminder and person: the run resolves
// yesterday's before it adds today's, and a row that no longer matches gets none. {field} in the title, message and url is the row's value (the Persian twin in Persian).

/// <summary>One reminder of a record type: when it is due (an expression over the row), who gets it (user fields), what it says and where it leads.</summary>
public sealed record RecordReminder(string Name, string When, IReadOnlyList<string> To, TranslatableText Title, TranslatableText Message, string Url, JsonObject? Where)
{
    /// <summary>SCRUM-1080: the date-time field whose time sends the reminder once; null = the daily reminder.</summary>
    public string? At { get; init; }

    /// <summary>SCRUM-1080: the date-time field that keeps when a timed reminder was sent.</summary>
    public string? Stamp { get; init; }

    /// <summary>SCRUM-1080: false for a reminder the daily run leaves out.</summary>
    public bool Daily { get; init; } = true;

    /// <summary>SCRUM-1080: the app setting (true or false, false when it is missing) that turns the daily run of this reminder on.</summary>
    public string? DailySetting { get; init; }

    /// <summary>SCRUM-1385: the time of day of its daily run ("time": "07:30"); null = the time of the setting.</summary>
    public TimeSpan? Time { get; init; }

    /// <summary>SCRUM-1080: the named values of its texts (<see cref="MessageValues"/>).</summary>
    public IReadOnlyDictionary<string, string> Show { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

public static class RecordReminders
{
    public const int MaxReminders = 5;
    public const int MaxRecipients = 3;
    public static readonly IReadOnlyCollection<string> Roots = ["values"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("reminder");

    /// <summary>The reminders of a valid payload; null when the record type declares none. SCRUM-1260: <paramref name="defaultUrl"/> is where a reminder leads when <c>url</c> is left out (a model's detail).</summary>
    public static IReadOnlyList<RecordReminder>? Parse(JsonNode? node, string? defaultUrl = null)
    {
        if (node is not JsonArray a) return null;
        var list = new List<RecordReminder>();
        foreach (var o in a.OfType<JsonObject>())
        {
            var to = EntityJson.Names(o["to"]).Where(n => n.Length > 0).ToList();
            if (EntityJson.Str(o["name"]) is not { } name || (EntityJson.Str(o["when"]) ?? (o["at"] is null && o["where"] is null ? null : "true")) is not { } when
                || (EntityJson.Str(o["url"]) ?? defaultUrl) is not { } url || to.Count == 0 || Text(o["title"]) is not { } title || Text(o["message"]) is not { } message) continue;
            list.Add(new(name, when, to, title, message, url, o["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null)
            {
                Show = MessageValues.Parse(o[MessageValues.Property]), Time = ReminderSchedule.Time(EntityJson.Str(o["time"])), At = EntityJson.Str(o["at"]), Stamp = EntityJson.Str(o["stamp"]),
                DailySetting = EntityJson.Str(o["daily"]), Daily = !(o["daily"] is JsonValue daily && daily.TryGetValue<bool>(out var everyDay) && !everyDay),
            });
        }
        return list.Count == 0 ? null : list;
    }

    private static TranslatableText? Text(JsonNode? n) => n is JsonObject t && EntityJson.Str(t["en"]) is { } en ? TranslatableText.Of(("en", en), ("fa", EntityJson.Str(t["fa"]) ?? en)) : null;

    /// <summary>The definition check of <c>reminders</c>; <paramref name="type"/> is the record type parsed from the same payload.</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray a || a.Count is 0 || a.Count > MaxReminders) { errors.Add(new("/reminders", "wrong-type", "Def_Err_Type", $"reminders is a list of 1 to {MaxReminders} reminders.")); return; }
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < a.Count; i++)
        {
            var at = $"/reminders/{i}";
            if (a[i] is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A reminder is an object { name, when, to, title, message, url, where }.")); continue; }
            foreach (var p in o) if (!Properties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a reminder."));
            if (EntityJson.Str(o["name"]) is not { } name || !RecordSql.IsName(name)) errors.Add(new($"{at}/name", "invalid-name", "Def_Err_Key", "A reminder name starts with a small letter and has letters and digits only (or is a slug)."));
            else if (!names.Add(name)) errors.Add(new($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The reminder '{name}' is declared twice."));
            // SCRUM-1080: at and stamp come together, two date-time fields of the record type
            if (o["at"] is not null || o["stamp"] is not null)
                foreach (var k in new[] { "at", "stamp" })
                    if (type.Field(EntityJson.Str(o[k])) is not { Type: "datetime" }) errors.Add(new($"{at}/{k}", "unknown-field", "Def_Err_UnknownField", "at (the time to remind) and stamp (when it was sent) are date-time fields of the record type and come together."));
            if (o["daily"] is { } daily && !(daily is JsonValue dv && (dv.TryGetValue<bool>(out _) || EntityJson.Str(dv) is { Length: > 0 and <= 100 } setting
                    && setting.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '_')))) errors.Add(new($"{at}/daily", "wrong-type", "Def_Err_Type", "daily is true, false or the name of an app setting."));
            if (o["time"] is { } time && (ReminderSchedule.Time(EntityJson.Str(time)) is null || o["at"] is not null)) errors.Add(new($"{at}/time", "wrong-type", "Def_Err_Type", "time is the time of day of a daily reminder, for example \"07:30\"."));
            if (o["when"] is null && (o["at"] is not null || o["where"] is JsonObject { Count: > 0 })) { }
            else if (EntityJson.Str(o["when"]) is not { } when || !ExpressionCompiler.TryCompile(when, out _, out _, Roots))
                errors.Add(new($"{at}/when", "invalid-expression", "Def_Err_Type", "when is an expression over values, true for a row that needs the reminder."));
            if (o["to"] is not JsonArray to || to.Count is 0 || to.Count > MaxRecipients) errors.Add(new($"{at}/to", "required", "Def_Err_Required", $"to lists 1 to {MaxRecipients} user fields of the record type."));
            else
                for (var j = 0; j < to.Count; j++)
                    if (EntityJson.Str(to[j]) is not { } f || !IsPerson(type, f)) errors.Add(new($"{at}/to/{j}", "unknown-field", "Def_Err_UnknownField", "A reminder goes to the person of a user field of the record type, or of a number field that holds a user id."));
            foreach (var k in new[] { "title", "message" })
                if (o[k] is null) errors.Add(new($"{at}/{k}", "required", "Def_Err_Required", $"A reminder has a {k} in fa and en."));
                else DataSourceDefinitionKind.CheckLabel(o[k], $"{at}/{k}", errors);
            if ((o["url"] is not null || !type.IsModel) && (EntityJson.Str(o["url"]) is not { } url || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\') || url.Length > 300))   // SCRUM-1260: a model's reminder leads to /m/x/{id} by default
                errors.Add(new($"{at}/url", "required", "Def_Err_Required", "url is a local address; {field} is the row's value, for example /p/x-details?id={id}."));
            MessageValues.Validate(o[MessageValues.Property], at, Roots, errors);   // SCRUM-1080
            foreach (var k in new[] { "title", "message", "url" })
                foreach (var n in Placeholders(o[k], type.IsModel).Where(x => k == "url" || (o[MessageValues.Property] as JsonObject)?.ContainsKey(x) != true))
                    if (!(n.Split('.') is [var lookup, _] ? type.Field(lookup) is { Type: "lookup" } l && RecordSql.IsModelKey(l.Target ?? "", out _, out _) : type.Readable(n))) errors.Add(new($"{at}/{k}", "unknown-field", "Def_Err_UnknownField", $"'{{{n}}}' is not a field of the record type."));
            if (o["where"] is null) continue;
            if (o["where"] is not JsonObject where) { errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value.")); continue; }
            if (!RecordFilter.IsWhere(where)) errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
            foreach (var n in RecordWhere.FieldNames(where))
                if (!type.Readable(n)) errors.Add(new($"{at}/where/{n}", "unknown-field", "Def_Err_UnknownField", $"'{n}' is not a field of the record type."));
        }
    }

    /// <summary>Whether <paramref name="name"/> names somebody a reminder can go to: a user or number field, a lookup to a user or an employee, or a field of the row a lookup to a model points to.</summary>
    private static bool IsPerson(RecordType type, string name) => name.Split('.') is [var lookup, var there]
        ? type.Field(lookup) is { Type: "lookup" } l && RecordSql.IsModelKey(l.Target ?? "", out _, out _) && RecordSql.IsName(there)
        : type.Field(name) is { } f && (f.Type is "user" or "number" || f.Type == "lookup" && RecordEntityLookups.EntityName(f.Target) is EmployeeEntity or "ApplicationUser");

    private const string EmployeeEntity = "Employee";

    /// <summary>The {field} names of a text or of the fa and en of a label; SCRUM-1260: a model's names are slugs ({due-date}).</summary>
    private static IEnumerable<string> Placeholders(JsonNode? node, bool slugs = false)
    {
        IEnumerable<string?> texts = node is JsonObject o ? o.Select(p => EntityJson.Str(p.Value)).ToList() : new List<string?> { EntityJson.Str(node) };
        foreach (var text in texts.OfType<string>())
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, slugs ? Name : @"\{([a-zA-Z][a-zA-Z0-9]{0,63})\}"))
                yield return m.Groups[1].Value;
    }

    /// <summary>A {field} of a text: a record field name or a slug (SCRUM-1260).</summary>
    private const string Name = @"\{([a-zA-Z][a-zA-Z0-9]{0,63}(?:-[a-z0-9]+)*(?:\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)?)\}";   // SCRUM-1080: or lookup.field

    /// <summary>The rows <paramref name="reminder"/> is due for and the person of each (a user name, or # and a user id), on <paramref name="now"/>. SCRUM-1417: a row whose when cannot be worked out is given to
    /// <paramref name="broken"/> and the others go on; without it the fault is thrown. Pure.</summary>
    public static IReadOnlyList<(int Id, string User)> Due(RecordReminder reminder, IEnumerable<IReadOnlyDictionary<string, object?>> rows, DateTime now,
        Action<ExpressionException, object?>? broken = null)
    {
        var compiled = ExpressionCompiler.Compile(reminder.When, Roots);
        var result = new List<(int, string)>();
        foreach (var row in rows)
        {
            try { if (!compiled.EvaluateCondition(Context(row, now))) continue; }
            catch (ExpressionException e) when (broken is not null) { broken(e, row.GetValueOrDefault("id")); continue; }
            if (row.GetValueOrDefault("id") is not { } rawId) continue;
            var id = System.Convert.ToInt32(rawId, CultureInfo.InvariantCulture);
            foreach (var user in reminder.To.SelectMany(t => People(row.GetValueOrDefault(t))).Where(s => s.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                result.Add((id, user));
        }
        return result;
    }

    /// <summary>The people a value names: a user name, or a user id (or several) as # and the id.</summary>
    private static IEnumerable<string> People(object? value) => value switch
    {
        string name => [name],
        int id => ["#" + id.ToString(CultureInfo.InvariantCulture)],
        IReadOnlyList<int> ids => ids.Select(id => "#" + id.ToString(CultureInfo.InvariantCulture)),
        _ => [],
    };

    private static ExpressionContext Context(IReadOnlyDictionary<string, object?> row, DateTime now)
        => new(new Dictionary<string, object?>
        {
            ["values"] = row.ToDictionary(r => r.Key, r => r.Value is DateTime d ? (object?)d.ToString("s", CultureInfo.InvariantCulture) : r.Value is DBNull ? null : r.Value, StringComparer.Ordinal),
        }, now);

    /// <summary>SCRUM-1080: the row with the named values of the reminder's texts beside its fields. Pure.</summary>
    public static IReadOnlyDictionary<string, object?> WithShown(RecordReminder reminder, IReadOnlyDictionary<string, object?> row, DateTime now)
    {
        if (reminder.Show.Count == 0) return row;
        var shown = new Dictionary<string, object?>(row, StringComparer.Ordinal);
        foreach (var (name, value) in MessageValues.Of(reminder.Show, Context(row, now).Roots, now)) shown[name] = value;
        return shown;
    }

    /// <summary>{field} in <paramref name="text"/> replaced by the row's value (a date as yyyy-MM-dd; the Persian twin for a Persian reader); <paramref name="escape"/> for an address. Pure.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, object?> row, CultureInfo culture, bool escape = false)
        => System.Text.RegularExpressions.Regex.Replace(text, Name, m =>
        {
            var name = m.Groups[1].Value;
            if (!row.ContainsKey(name)) return m.Value;
            var value = culture.TwoLetterISOLanguageName == "fa" && row.GetValueOrDefault(name + "Fa") is string fa && fa.Trim().Length > 0 ? fa : row[name];
            var shown = value is DateTime d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : value is DBNull ? "" : EntityJson.Show(value);
            return escape ? Uri.EscapeDataString(shown) : shown;
        });

    /// <summary>The related type of the notifications of a reminder (one active per row and person).</summary>
    public static string RelatedType(RecordType type, RecordReminder reminder) => $"record:{type.Key}:{reminder.Name}";

    /// <summary>SCRUM-1385: the times of day the daily reminders run at: <paramref name="setting"/> and the own <c>time</c> of a reminder.</summary>
    public static async Task<IReadOnlyList<TimeSpan>> TimesAsync(IServiceProvider services, TimeSpan setting, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        return [.. (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct)).SelectMany(t => t.Reminders ?? []).Select(r => r.Time).OfType<TimeSpan>().Append(setting).Distinct()];
    }

    /// <summary>One run: the reminders with <c>at</c> (SCRUM-1080, <paramref name="timed"/>), or the daily ones <paramref name="wanted"/> keeps; the number of notifications sent.</summary>
    public static Task<int> RunAsync(IServiceProvider services, DateTime now, CultureInfo culture, bool timed, Func<RecordReminder, bool> wanted, CancellationToken ct)
    {
        var settings = services.GetService<IConfiguration>();
        return RunAsync(services, now, culture, timed, (_, r) => wanted(r) && (timed || r.Daily && (r.DailySetting is null || bool.TryParse(settings?[r.DailySetting], out var on) && on)), ct);
    }

    /// <summary>SCRUM-1080: the same run for the reminders <paramref name="wanted"/> keeps.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime now, CultureInfo culture, bool timed, Func<RecordType, RecordReminder, bool> wanted, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var sent = 0;
        foreach (var type in (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct)))   // SCRUM-1260: the models [m].[x] that declare reminders too
            foreach (var reminder in (type.Reminders ?? []).Where(r => r.At is not null == timed && wanted(type, r)))
            {
                try { await foreach (var count in SendAsync(services, type, reminder, now, culture, ct)) sent += count; }
                catch (Exception ex) when (ex is GridQueryException or System.Data.Common.DbException or ExpressionException)
                {
                    // a record type whose table is not set up yet, or a when that does not compile, sends nothing; the start-up check names it
                    ScheduledRuns.Logger(services)?.LogWarning(ex, "The rows of the reminder {Reminder} of {Type} could not be read.", reminder.Name, type.Key);
                }
            }
        return sent;
    }

    /// <summary>SCRUM-1384: sends one reminder for every row it reads, <see cref="ScheduledRuns.Batch"/> rows at a time by their id, so a row that stays in the condition keeps no other one waiting.</summary>
    private static async IAsyncEnumerable<int> SendAsync(IServiceProvider services, RecordType type, RecordReminder reminder, DateTime now, CultureInfo culture,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, reminder.Where, null, ct), null);
        if (reminder.At is { } at)
        {
            filter.Add($"{RecordSql.Column(type, at)} <= {filter.Param(now)}");
            filter.Add($"{RecordSql.Column(type, reminder.Stamp!)} IS NULL");
        }
        var id = RecordSql.Sys(type, "id");
        filter.Add($"{id} > {filter.Param(0)}");   // the last parameter: the last id of the batch before
        var names = type.Fields.Select(f => f.Name).Prepend("id").ToList();
        var sql = $"SELECT TOP ({ScheduledRuns.Batch}) {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {id};";
        List<Dictionary<string, object?>> rows;
        do
        {
            rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, names, ct);
            if (rows.Count == 0) yield break;
            parameters[^1] = IdOf(rows[^1]);
            yield return await SendAsync(services, type, reminder, rows, now, culture, ct);
        }
        while (rows.Count == ScheduledRuns.Batch);
    }

    private static int IdOf(Dictionary<string, object?> row) => System.Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

    /// <summary>The notifications of the due rows of one batch. A row is told to all its people and, with a time of its own, stamped in one transaction, so a run that stops sends none of them twice.</summary>
    private static async Task<int> SendAsync(IServiceProvider services, RecordType type, RecordReminder reminder, List<Dictionary<string, object?>> rows, DateTime now, CultureInfo culture, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        await PeopleAsync(services, db, type, reminder, rows, ct);
        var due = Due(reminder, rows, now, (e, id) => BrokenConditions.Log(services, e, $"the reminder {reminder.Name} of {type.Key}", id)).ToLookup(d => d.Id, d => d.User);
        if (due.Count == 0) return 0;
        var users = await UsersAsync(db, due.SelectMany(d => d), ct);
        var byId = rows.Where(r => due.Contains(IdOf(r))).ToDictionary(IdOf);
        await LookedUpAsync(services, db, type, reminder, byId.Values, ct);
        var related = RelatedType(type, reminder);
        var notifications = services.GetRequiredService<INotificationService>();
        return await ScheduledRuns.EachAsync(services, related, byId.Keys, id => RecordTransaction.RunAsync(db, async () =>
        {
            var told = due[id].Where(users.ContainsKey).Select(u => users[u]).Distinct().ToList();
            if (told.Count == 0) return 0;
            var row = WithShown(reminder, byId[id], now);
            if (reminder.At is null)
                foreach (var user in told) await notifications.ResolveRelatedAsync(user, related, id);   // yesterday's reminder of this row gives way to today's
            await notifications.CreateManyAsync(told, Fill(reminder.Title.Resolve(culture), row, culture), Fill(reminder.Message.Resolve(culture), row, culture),
                Fill(reminder.Url, row, culture, escape: true), related, id);
            if (reminder.Stamp is { } stamp && reminder.At is not null)   // SCRUM-1080
                await RecordAudit.UpdateAsync(db, type, $"{RecordSql.Column(type, stamp)} = @p0", $"{RecordSql.Sys(type, "id")} = @p1", [now, id],
                    new Dictionary<string, object?>(StringComparer.Ordinal) { [stamp] = now }, null, ct);
            return told.Count;
        }, _ => true, ct), ct);
    }

    /// <summary>The user id of each name the rows give: a user name, or (SCRUM-1080) <c>#</c> and the id itself.</summary>
    private static async Task<Dictionary<string, int>> UsersAsync(PEMSDbContext db, IEnumerable<string> people, CancellationToken ct)
    {
        var names = people.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var users = (await db.Users.AsNoTracking().Where(u => names.Contains(u.UserName!)).Select(u => new { u.Id, u.UserName }).ToListAsync(ct))
            .GroupBy(u => u.UserName!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            if (name.StartsWith('#') && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) users[name] = id;
        return users;
    }

    /// <summary>SCRUM-1080: the people of <c>to</c> that are not in the row itself: a field of the row a lookup points to, and the active users of an employee.</summary>
    private static async Task PeopleAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordReminder reminder, IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        await LookedUpAsync(services, db, type, reminder.To.Where(t => t.Contains('.')), rows, ct);
        foreach (var to in reminder.To)
        {
            var field = to.Split('.') is [var lookup, var there]
                ? type.Field(lookup)?.Target is { } key && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is { } target ? target.Field(there) : null
                : type.Field(to);
            if (field?.Type != "lookup" || RecordEntityLookups.EntityName(field.Target) != EmployeeEntity) continue;
            var employees = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(to))).OfType<int>().Distinct().ToList();
            var users = (await db.Users.AsNoTracking().Where(u => u.IsActive && u.EmployeeId != null && employees.Contains(u.EmployeeId.Value)).Select(u => new { u.Id, Employee = u.EmployeeId!.Value }).ToListAsync(ct))
                .GroupBy(u => u.Employee).ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Select(u => u.Id).ToList());
            foreach (var row in rows) row[to] = RecordLookups.Id(row.GetValueOrDefault(to)) is { } id ? users.GetValueOrDefault(id) : null;
        }
    }

    private static async Task<Dictionary<int, Dictionary<string, object?>>> ByIdAsync(PEMSDbContext db, RecordType type, IReadOnlyCollection<object?> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new();
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Among(RecordSql.Sys(type, "id"), ids);
        var names = RecordFields.All(type);
        var sql = $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};";
        return (await RecordDb.RowsAsync(db, sql, parameters, names, ct)).ToDictionary(IdOf);
    }

    /// <summary>SCRUM-1080: adds the values of the <c>{lookup.field}</c> placeholders to the rows, under that name.</summary>
    private static async Task LookedUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordReminder reminder, IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var paths = new[] { reminder.Title, reminder.Message }.SelectMany(t => t.Texts.Values).Append(reminder.Url)
            .SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, Name).Select(m => m.Groups[1].Value)).Where(n => n.Contains('.')).ToList();
        await LookedUpAsync(services, db, type, paths, rows, ct);
    }

    private static async Task LookedUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IEnumerable<string> names, IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var paths = names.Distinct(StringComparer.Ordinal).Select(n => (Name: n, Parts: n.Split('.'))).ToList();
        foreach (var lookup in paths.GroupBy(p => p.Parts[0], StringComparer.Ordinal))
        {
            if (type.Field(lookup.Key)?.Target is not { } key || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is not { } target) continue;
            var ids = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(lookup.Key))).OfType<int>().Distinct().Select(id => (object?)id).ToList();
            var found = await ByIdAsync(db, target, ids, ct);
            foreach (var row in rows)
            {
                var there = RecordLookups.Id(row.GetValueOrDefault(lookup.Key)) is { } id ? found.GetValueOrDefault(id) : null;
                foreach (var (name, parts) in lookup) row[name] = there?.GetValueOrDefault(parts[1]);
            }
        }
    }
}

/// <summary>appsettings <c>"RecordReminders": { "Enabled": true, "RunAtLocalTime": "07:00", "Culture": "fa" }</c>: on by default (a record type without reminders sends nothing).</summary>
public sealed class RecordReminderOptions
{
    public bool Enabled { get; set; } = true;
    public string RunAtLocalTime { get; set; } = "07:00";
    public string Culture { get; set; } = "fa";

    /// <summary>SCRUM-1080: how often the reminders with <c>at</c> are looked at, in minutes; 0 = never.</summary>
    public int TimedIntervalMinutes { get; set; } = 5;
}

/// <summary>SCRUM-1080: the run of the reminders with a time of their own (<c>at</c>), every <see cref="RecordReminderOptions.TimedIntervalMinutes"/> (never at start-up); the logic is in <see cref="RecordReminders"/>.</summary>
public sealed class RecordTimedReminderBackgroundService(IServiceScopeFactory scopes, IOptions<RecordReminderOptions> options, ILogger<RecordTimedReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled || o.TimedIntervalMinutes <= 0) { logger.LogInformation("Timed record reminders are off."); return; }
        var culture = ScheduledRuns.CultureOf(o.Culture);
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(o.TimedIntervalMinutes), stoppingToken);
            using var scope = scopes.CreateScope();
            var sent = await RecordReminders.RunAsync(scope.ServiceProvider, DateTime.Now, culture, timed: true, _ => true, stoppingToken);
            if (sent > 0) logger.LogInformation("Timed record reminders sent: {Count}.", sent);
        }, stoppingToken);
    }
}

/// <summary>The time of day of a daily run: the text of a setting (HH:mm) and the next moment it comes.</summary>
public static class ReminderSchedule
{
    public static readonly TimeSpan DefaultTime = new(7, 30, 0);

    /// <summary>The time of a setting; a text that is not a time of day gives the default, so a wrong setting never stops the service.</summary>
    public static TimeSpan ParseTime(string? text) => Time(text) ?? DefaultTime;

    /// <summary>A time of day as HH:mm; null for any other text.</summary>
    public static TimeSpan? Time(string? text)
        => TimeSpan.TryParseExact(text?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromHours(24) ? t : null;

    /// <summary>The next run: today when the time is still ahead, else tomorrow.</summary>
    public static DateTime NextRun(DateTime now, TimeSpan timeOfDay)
    {
        var candidate = now.Date + timeOfDay;
        return candidate > now ? candidate : candidate.AddDays(1);
    }
}

/// <summary>SCRUM-1210: the daily run of the record reminders, at the set time (never at start-up); the logic is in <see cref="RecordReminders"/>.</summary>
public sealed class RecordReminderBackgroundService(IServiceScopeFactory scopes, IOptions<RecordReminderOptions> options, ILogger<RecordReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) { logger.LogInformation("Record reminders are off (RecordReminders:Enabled=false)."); return; }
        var time = ReminderSchedule.ParseTime(o.RunAtLocalTime);
        var culture = ScheduledRuns.CultureOf(o.Culture);
        await ScheduledRuns.LoopAsync(logger, async () =>
        {
            var now = DateTime.Now;
            var next = (await TimesAsync(time, stoppingToken)).Min(t => ReminderSchedule.NextRun(now, t));
            var wait = next - DateTime.Now;
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), stoppingToken);
            using var scope = scopes.CreateScope();
            var sent = await RecordReminders.RunAsync(scope.ServiceProvider, DateTime.Now, culture, timed: false, r => (r.Time ?? time) == next.TimeOfDay, stoppingToken);
            logger.LogInformation("Record reminders sent: {Count}.", sent);
        }, stoppingToken);
    }

    /// <summary>SCRUM-1385: the times of the reminders; the time of the setting alone when they cannot be read.</summary>
    private async Task<IReadOnlyList<TimeSpan>> TimesAsync(TimeSpan setting, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            return await RecordReminders.TimesAsync(scope.ServiceProvider, setting, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The times of the record reminders could not be read.");
            return [setting];
        }
    }
}
