using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>Who a reminder goes to and the rows its text reads.</summary>
public static partial class RecordReminders
{
    /// <summary>The user id of each name the rows give: a user name, or <c>#</c> and the id itself.</summary>
    private static async Task<Dictionary<string, int>> UsersAsync(PEMSDbContext db, IEnumerable<string> people, CancellationToken ct)
    {
        var names = people.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var users = (await db.Users.AsNoTracking().Where(u => names.Contains(u.UserName!)).Select(u => new { u.Id, u.UserName }).ToListAsync(ct))
            .GroupBy(u => u.UserName!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            if (name.StartsWith('#') && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) users[name] = id;
        return users;
    }

    /// <summary>The people of <c>to</c> that are not in the row itself: a field of the row a lookup points to, and the active users of an employee.</summary>
    private static async Task PeopleAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordReminder reminder,
        IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        await LookedUpAsync(services, db, type, reminder.To.Where(t => t.Contains('.')), rows, ct);
        foreach (var to in reminder.To)
        {
            var field = to.Split('.') is [var lookup, var there]
                ? type.Field(lookup)?.Target is { } key && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is { } target
                    ? target.Field(there) : null
                : type.Field(to);
            if (field?.Type != "lookup" || OldTargets.TableOf(field.Target) != EmployeeEntity) continue;
            var employees = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(to))).OfType<int>().Distinct().ToList();
            var users = (await db.Users.AsNoTracking().Where(u => u.IsActive && u.EmployeeId != null && employees.Contains(u.EmployeeId.Value))
                .Select(u => new { u.Id, Employee = u.EmployeeId!.Value }).ToListAsync(ct))
                .GroupBy(u => u.Employee).ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Select(u => u.Id).ToList());
            foreach (var row in rows) row[to] = RecordLookups.Id(row.GetValueOrDefault(to)) is { } id ? users.GetValueOrDefault(id) : null;
        }
    }

    private static async Task<Dictionary<int, Dictionary<string, object?>>> ByIdAsync(PEMSDbContext db, RecordType type, IReadOnlyCollection<object?> ids,
        CancellationToken ct)
    {
        if (ids.Count == 0) return new();
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Among(RecordSql.Column(type, "id"), ids);
        var names = RecordFields.All(type);
        var sql = $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};";
        return (await RecordDb.RowsAsync(db, sql, parameters, names, ct)).ToDictionary(RecordDb.IdOf);
    }

    /// <summary>Adds the values of the <c>{lookup.field}</c> placeholders to the rows, under that name.</summary>
    private static async Task LookedUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordReminder reminder,
        IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var paths = new[] { reminder.Title, reminder.Message }.SelectMany(t => t.Texts.Values).Append(reminder.Url)
            .SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, Name).Select(m => m.Groups[1].Value)).Where(n => n.Contains('.')).ToList();
        await LookedUpAsync(services, db, type, paths, rows, ct);
    }

    private static async Task LookedUpAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IEnumerable<string> names,
        IReadOnlyCollection<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var paths = names.Distinct(StringComparer.Ordinal).Select(n => (Name: n, Parts: n.Split('.'))).ToList();
        foreach (var lookup in paths.GroupBy(p => p.Parts[0], StringComparer.Ordinal))
        {
            if (type.Field(lookup.Key)?.Target is not { } key || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is not { } target)
                continue;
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
