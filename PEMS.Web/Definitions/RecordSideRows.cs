using System.Globalization;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// the writes of the fields an adopted model stores outside its own row (ModelAdoption.Children, ModelAdoption.Links). The record's INSERT and UPDATE
// leave these fields out (ModelAdoptions.WriteColumns gives them no column); after the record's own row is written, in the same transaction:
//   - the fields of one side row (same child, key and fixed values) are written together: UPDATE the row, and INSERT it when there was none (the other required
//   columns of a new row take
//     the values a new entity has, AdoptedChild.Defaults). The audit row is the side entity's, with the side row's own key, as the EF audit wrote it.
//   - a link list that is among the written values replaces the record's link rows: DELETE all, INSERT one per id (AdoptedLinks.Ids). A list that was not
//   posted leaves the links alone.
// The statements are planned by pure methods (ChildStatements, LinkStatements), so they are tested without a database.

/// <summary>One statement of a side write: its SQL and parameters; <see cref="Audit"/> names the audit columns an UPDATE's OUTPUT carries (null: none),
/// <see cref="OnlyIfNone"/> runs it only when the statement before changed no row.</summary>
public sealed record SideStatement(string Sql, IReadOnlyList<object?> Parameters, IReadOnlyList<RecordAuditColumn>? Audit = null, bool OnlyIfNone = false,
    string? Entity = null);

public static class RecordSideRows
{
    /// <summary>Whether <paramref name="written"/> holds a field of <paramref name="type"/> that is stored outside the record's own row.</summary>
    public static bool Any(RecordType type, IReadOnlyDictionary<string, object?> written)
        => type.Adopt is { } adopt && (adopt.Children.Count > 0 || adopt.Links.Count > 0) && written.Keys.Any(adopt.IsSide);

    /// <summary>
    /// The statements that write the side-row fields among <paramref name="written"/> for the record <paramref name="id"/>: per side row an UPDATE (with the
    /// audit OUTPUT) and the INSERT that runs when the UPDATE met no row. @p0 is the record's id.
    /// </summary>
    public static IReadOnlyList<SideStatement> ChildStatements(RecordType type, AdoptedTable table, int id, IReadOnlyDictionary<string, object?> written)
    {
        var statements = new List<SideStatement>();
        foreach (var group in written.Where(w => table.Children.ContainsKey(w.Key)).GroupBy(w => table.Children[w.Key].Row, StringComparer.Ordinal))
        {
            var first = table.Children[group.First().Key];
            var fixedValues = first.Where.OrderBy(w => w.Key, StringComparer.Ordinal).ToList();
            var parameters = new List<object?> { id };
            var sets = new List<(string Column, string Param)>();
            var audit = new List<RecordAuditColumn>();
            foreach (var (slug, value) in group)
            {
                var child = table.Children[slug];
                sets.Add((child.Column, RecordDb.Param(parameters, value)));
                audit.Add(new RecordAuditColumn(child.Column, child.Column.Trim('[', ']'), value, type.Field(slug)?.ReadRoles is not null));
            }
            var picked = $"{first.Key} = @p0{string.Concat(fixedValues.Select(w => $" AND {w.Key} = {ModelAdoptions.Literal(w.Value)}"))}";
            var rowKey = first.RowKey ?? first.Key;
            statements.Add(new SideStatement($"UPDATE {first.Child} SET {string.Join(", ", sets.Select(s => $"{s.Column} = {s.Param}"))} OUTPUT "
                + $"INSERTED.{rowKey}{string.Concat(audit.Select(c => $", DELETED.{c.Column}, INSERTED.{c.Column}"))} WHERE {picked};",
                parameters, audit, Entity: first.Entity));
            // a new side row: the key, the fixed values, the written fields, then the other required columns as a new entity has them
            var insertParameters = new List<object?>(parameters);
            var columns = new List<string> { first.Key };
            var values = new List<string> { "@p0" };
            foreach (var w in fixedValues) { columns.Add(w.Key); values.Add(ModelAdoptions.Literal(w.Value)); }
            foreach (var s in sets) { columns.Add(s.Column); values.Add(s.Param); }
            foreach (var (column, value) in first.Defaults())
            {
                if (columns.Contains(column, StringComparer.Ordinal)) continue;
                columns.Add(column);
                values.Add(RecordDb.Param(insertParameters, value));
            }
            statements.Add(new SideStatement($"INSERT INTO {first.Child} ({string.Join(", ", columns)}) OUTPUT INSERTED.{rowKey} VALUES "
                + $"({string.Join(", ", values)});", insertParameters, OnlyIfNone: true, Entity: first.Entity));
        }
        return statements;
    }

    /// <summary>
    /// The statements that replace the link rows of the record <paramref name="id"/> for each link list among <paramref name="written"/>: one DELETE, then one
    /// INSERT per linked id (<see cref="AdoptedLinks.Ids"/>). @p0 is the record's id. Only the rows with a linked id of this list go, so two lists may share a
    /// join table (people in one column, companies in another).
    /// </summary>
    public static IReadOnlyList<SideStatement> LinkStatements(AdoptedTable table, int id, IReadOnlyDictionary<string, object?> written)
    {
        var statements = new List<SideStatement>();
        foreach (var (slug, posted) in written.Where(w => table.Links.ContainsKey(w.Key)))
        {
            var links = table.Links[slug];
            statements.Add(new SideStatement($"DELETE FROM {links.Links} WHERE {links.Key} = @p0 AND {links.Value} IS NOT NULL{links.Only("AND")};", [id]));
            var fixedValues = links.Fixed;
            var place = 0;
            if (links.Text is { } text)   // named texts, one line each
            {
                foreach (var (name, value) in links.Lines(posted))
                {
                    place++;
                    statements.Add(new SideStatement($"INSERT INTO {links.Links} ({links.Key}, {links.Value}, "
                        + $"{text}{(links.Order is null ? "" : ", " + links.Order)}{string.Concat(fixedValues.Select(w => ", " + w.Key))}) VALUES (@p0, @p1, "
                        + $"@p2{(links.Order is null ? "" : ", " + place.ToString(CultureInfo.InvariantCulture))}"
                        + $"{string.Concat(fixedValues.Select(w => ", " + ModelAdoptions.Literal(w.Value)))});",
                        [id, name, value]));
                }
                continue;
            }
            foreach (var linked in links.Ids(posted, id))
            {
                place++;   // a list that keeps its order writes the place of each id
                statements.Add(new SideStatement($"INSERT INTO {links.Links} ({links.Key}, "
                    + $"{links.Value}{(links.Order is null ? "" : ", " + links.Order)}{string.Concat(fixedValues.Select(w => ", " + w.Key))}) VALUES (@p0, "
                    + $"@p1{(links.Order is null ? "" : ", " + place.ToString(CultureInfo.InvariantCulture))}"
                    + $"{string.Concat(fixedValues.Select(w => ", " + (w.Value == "{now}" ? "SYSDATETIME()" : ModelAdoptions.Literal(w.Value))))});",
                    [id, linked]));
            }
        }
        return statements;
    }

    /// <summary>Writes the side-row fields and the link lists among <paramref name="written"/> for the record <paramref name="id"/>, in the running
    /// transaction, with the audit rows of the side rows.</summary>
    internal static async Task WriteAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> written, string? userName,
        CancellationToken ct)
    {
        if (!Any(type, written) || ModelAdoptions.TableOf(type.Key) is not { } table) return;
        var entries = new List<RecordAuditRow>();
        var changed = 0;
        foreach (var statement in ChildStatements(type, table, id, written))
        {
            if (statement.OnlyIfNone && changed > 0) continue;
            var names = new List<string> { "id" };
            for (var i = 0; i < (statement.Audit?.Count ?? 0); i++)
                { names.Add("old" + i.ToString(CultureInfo.InvariantCulture)); names.Add("new" + i.ToString(CultureInfo.InvariantCulture)); }
            var rows = await RecordDb.RowsAsync(db, statement.Sql, statement.Parameters, names, ct);
            changed = rows.Count;
            foreach (var row in rows)
                if (statement.Audit is null)
                    entries.Add(new RecordAuditRow(statement.Entity!, Convert.ToString(row["id"], CultureInfo.InvariantCulture) ?? "", "Insert", null));
                else if (RecordAudit.Summary(statement.Audit,
                    statement.Audit.Select((_, i) => (row["old" + i.ToString(CultureInfo.InvariantCulture)],
                    row["new" + i.ToString(CultureInfo.InvariantCulture)])).ToList()) is { } summary)
                    entries.Add(new RecordAuditRow(statement.Entity!, Convert.ToString(row["id"], CultureInfo.InvariantCulture) ?? "", "Update", summary));
        }
        foreach (var statement in LinkStatements(table, id, written)) await RecordDb.ExecuteAsync(db, statement.Sql, statement.Parameters, ct);
        await RecordAudit.WriteAsync(db, entries, userName, ct);
    }
}
