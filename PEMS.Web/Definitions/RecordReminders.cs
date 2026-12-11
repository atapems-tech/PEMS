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
using PEMS.Web.BackgroundJobs;

namespace PEMS.Web.Definitions;

// SCRUM-1210 (Robust Flexible DEC, engine extend; ADR-0017, guideline 10): a record type declares the reminders of its rows, so a module made of definitions reminds people of an overdue action,
// an expiring report or an open finding without a background service of its own:
//   "reminders": [ { "name": "overdue", "when": "values.dueOn != null and diffDays(today(), values.dueOn) > 0 and values.state != 'DONE'", "to": ["doer", "followUpOwner"],
//                    "title": { "fa": "...", "en": "Overdue action" }, "message": { "fa": "...", "en": "{code} was due on {dueOn}." }, "url": "/p/x-details?id={entryId}", "where": { "isActive": true } } ]
// Once a day (RecordReminders:RunAtLocalTime, on unless RecordReminders:Enabled is false) every active row of the type (at most MaxRowsPerReminder, after the fixed where) is checked with when
// (ADR-0015, root values, today() = the run day); the people of the user fields in to get an in-app notification (INotificationService), one active per row, reminder and person: the run resolves
// yesterday's before it adds today's, and a row that no longer matches gets none. {field} in the title, message and url is the row's value (the Persian twin in Persian).

/// <summary>One reminder of a record type: when it is due (an expression over the row), who gets it (user fields), what it says and where it leads.</summary>
public sealed record RecordReminder(string Name, string When, IReadOnlyList<string> To, TranslatableText Title, TranslatableText Message, string Url, JsonObject? Where);

public static class RecordReminders
{
    public const int MaxReminders = 5;
    public const int MaxRecipients = 3;
    public const int MaxRowsPerReminder = 500;
    public static readonly IReadOnlyCollection<string> Roots = ["values"];
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "name", "when", "to", "title", "message", "url", "where" };

    /// <summary>The reminders of a valid payload; null when the record type declares none. SCRUM-1260: <paramref name="defaultUrl"/> is where a reminder leads when <c>url</c> is left out (a model's detail).</summary>
    public static IReadOnlyList<RecordReminder>? Parse(JsonNode? node, string? defaultUrl = null)
    {
        if (node is not JsonArray a) return null;
        var list = new List<RecordReminder>();
        foreach (var o in a.OfType<JsonObject>())
        {
            var to = EntityJson.Names(o["to"]).Where(n => n.Length > 0).ToList();
            if (EntityJson.Str(o["name"]) is not { } name || EntityJson.Str(o["when"]) is not { } when || (EntityJson.Str(o["url"]) ?? defaultUrl) is not { } url || to.Count == 0
                || Text(o["title"]) is not { } title || Text(o["message"]) is not { } message) continue;
            list.Add(new(name, when, to, title, message, url, o["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null));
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
            if (EntityJson.Str(o["when"]) is not { } when || !ExpressionCompiler.TryCompile(when, out _, out _, Roots))
                errors.Add(new($"{at}/when", "invalid-expression", "Def_Err_Type", "when is an expression over values, true for a row that needs the reminder."));
            if (o["to"] is not JsonArray to || to.Count is 0 || to.Count > MaxRecipients) errors.Add(new($"{at}/to", "required", "Def_Err_Required", $"to lists 1 to {MaxRecipients} user fields of the record type."));
            else
                for (var j = 0; j < to.Count; j++)
                    if (EntityJson.Str(to[j]) is not { } f || type.Field(f) is not { Type: "user" }) errors.Add(new($"{at}/to/{j}", "unknown-field", "Def_Err_UnknownField", "A reminder goes to the person of a user field of the record type."));
            foreach (var k in new[] { "title", "message" })
                if (o[k] is null) errors.Add(new($"{at}/{k}", "required", "Def_Err_Required", $"A reminder has a {k} in fa and en."));
                else DataSourceDefinitionKind.CheckLabel(o[k], $"{at}/{k}", errors);
            if ((o["url"] is not null || !type.IsModel) && (EntityJson.Str(o["url"]) is not { } url || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\') || url.Length > 300))   // SCRUM-1260: a model's reminder leads to /m/x/{id} by default
                errors.Add(new($"{at}/url", "required", "Def_Err_Required", "url is a local address; {field} is the row's value, for example /p/x-details?id={id}."));
            foreach (var k in new[] { "title", "message", "url" })
                foreach (var n in Placeholders(o[k], type.IsModel))
                    if (!type.Readable(n)) errors.Add(new($"{at}/{k}", "unknown-field", "Def_Err_UnknownField", $"'{{{n}}}' is not a field of the record type."));
            if (o["where"] is null) continue;
            if (o["where"] is not JsonObject where) { errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value.")); continue; }
            foreach (var (n, _) in where)
                if (!type.Readable(n)) errors.Add(new($"{at}/where/{n}", "unknown-field", "Def_Err_UnknownField", $"'{n}' is not a field of the record type."));
        }
    }

    /// <summary>The {field} names of a text or of the fa and en of a label; SCRUM-1260: a model's names are slugs ({due-date}).</summary>
    private static IEnumerable<string> Placeholders(JsonNode? node, bool slugs = false)
    {
        IEnumerable<string?> texts = node is JsonObject o ? o.Select(p => EntityJson.Str(p.Value)).ToList() : new List<string?> { EntityJson.Str(node) };
        foreach (var text in texts.OfType<string>())
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, slugs ? Name : @"\{([a-zA-Z][a-zA-Z0-9]{0,63})\}"))
                yield return m.Groups[1].Value;
    }

    /// <summary>A {field} of a text: a record field name or a slug (SCRUM-1260).</summary>
    private const string Name = @"\{([a-zA-Z][a-zA-Z0-9]{0,63}(?:-[a-z0-9]+)*)\}";

    /// <summary>The rows <paramref name="reminder"/> is due for and the person of each (a user name), on <paramref name="now"/>. A row whose when does not work out is skipped. Pure.</summary>
    public static IReadOnlyList<(int Id, string User)> Due(RecordReminder reminder, IEnumerable<IReadOnlyDictionary<string, object?>> rows, DateTime now)
    {
        var compiled = ExpressionCompiler.Compile(reminder.When, Roots);
        var result = new List<(int, string)>();
        foreach (var row in rows)
        {
            object? hit;
            try
            {
                var values = row.ToDictionary(r => r.Key, r => r.Value is DateTime d ? (object?)d.ToString("s", CultureInfo.InvariantCulture) : r.Value is DBNull ? null : r.Value, StringComparer.Ordinal);
                hit = compiled.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, now));
            }
            catch (ExpressionException) { continue; }
            if (hit is not true || row.GetValueOrDefault("id") is not { } rawId) continue;
            var id = System.Convert.ToInt32(rawId, CultureInfo.InvariantCulture);
            foreach (var user in reminder.To.Select(t => row.GetValueOrDefault(t) as string).OfType<string>().Where(s => s.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                result.Add((id, user));
        }
        return result;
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

    /// <summary>One run: the reminders of every record type that declares them; the number of notifications sent.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime now, CultureInfo culture, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var notifications = services.GetRequiredService<INotificationService>();
        var sent = 0;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var type in (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct)))   // SCRUM-1260: the models [m].[x] that declare reminders too
        {
            if (type.Reminders is not { } reminders) continue;
            var names = type.Fields.Select(f => f.Name).Prepend("id").ToList();
            foreach (var reminder in reminders)
            {
                try
                {
                    var parameters = new List<object?>();
                    var filter = new RecordFilter(type, parameters);
                    filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
                    filter.Fixed(reminder.Where, null);
                    var sql = $"SELECT TOP ({MaxRowsPerReminder}) {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};";
                    var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
                    var due = Due(reminder, rows, now);
                    if (due.Count == 0) continue;
                    var userNames = due.Select(d => d.User).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var users = (await db.Users.AsNoTracking().Where(u => userNames.Contains(u.UserName!)).Select(u => new { u.Id, u.UserName }).ToListAsync(ct))
                        .GroupBy(u => u.UserName!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
                    var byId = rows.ToDictionary(r => System.Convert.ToInt32(r["id"], CultureInfo.InvariantCulture));
                    var related = RelatedType(type, reminder);
                    foreach (var (id, user) in due)
                    {
                        if (!users.TryGetValue(user, out var userId)) continue;
                        var row = byId[id];
                        await notifications.ResolveRelatedAsync(userId, related, id);   // yesterday's reminder of this row gives way to today's
                        await notifications.CreateAsync(userId, Fill(reminder.Title.Resolve(culture), row, culture), Fill(reminder.Message.Resolve(culture), row, culture),
                            Fill(reminder.Url, row, culture, escape: true), related, id);
                        sent++;
                    }
                }
                catch (Exception ex) when (ex is GridQueryException or System.Data.Common.DbException or ExpressionException)
                {
                    // a record type whose table is not set up yet, or a when that does not compile, sends nothing; the start-up check names it
                }
            }
        }
        return sent;
    }
}

/// <summary>appsettings <c>"RecordReminders": { "Enabled": true, "RunAtLocalTime": "07:00", "Culture": "fa" }</c>: on by default (a record type without reminders sends nothing).</summary>
public sealed class RecordReminderOptions
{
    public bool Enabled { get; set; } = true;
    public string RunAtLocalTime { get; set; } = "07:00";
    public string Culture { get; set; } = "fa";
}

/// <summary>SCRUM-1210: the daily run of the record reminders, at the set time (never at start-up); the logic is in <see cref="RecordReminders"/>.</summary>
public sealed class RecordReminderBackgroundService(IServiceScopeFactory scopes, IOptions<RecordReminderOptions> options, ILogger<RecordReminderBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) { logger.LogInformation("Record reminders are off (RecordReminders:Enabled=false)."); return; }
        var time = LetterReminderSchedule.ParseTime(o.RunAtLocalTime);
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(o.Culture); } catch (CultureNotFoundException) { culture = CultureInfo.GetCultureInfo("fa"); }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var wait = LetterReminderSchedule.NextRun(DateTime.Now, time) - DateTime.Now;
                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), stoppingToken);
                using var scope = scopes.CreateScope();
                var sent = await RecordReminders.RunAsync(scope.ServiceProvider, DateTime.Now, culture, stoppingToken);
                logger.LogInformation("Record reminders sent: {Count}.", sent);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { logger.LogError(ex, "Record reminder run failed."); }
        }
    }
}
