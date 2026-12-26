using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1, e08): the user's filter and sort of a record grid by a lookup column whose label is a template, by its name:
//   "lookups": [ { "name": "requestedBy", "field": "requested-by", "label": "{FirstName} {LastName}" } ]      a filter requestedBy contains "Ali", a sort by requestedBy
// It is RecordLabelColumns for the labels that file leaves out. The value compared is the text the column shows (an empty part drops itself and its joining text, as EntityLabel.Format), so every
// part must be a text of the target. Refused, as before, for a label the reader may not see: a target model whose read right, field right or row access keeps something from the reader, and an
// entity the lookup field does not label itself (labelWith: model) unless the column is read under the source (labelAccess: grid).
public static class RecordLabelTemplates
{
    private static readonly Regex Part = new(@"\{([^{}]*)\}", RegexOptions.CultureInvariant);

    /// <summary>The lookup of <paramref name="lookups"/> a filter or sort names, when it shows a template of the looked-up row's own values.</summary>
    public static (JsonObject Lookup, string Field, string Label)? Of(JsonArray? lookups, string name, string culture)
        => (lookups ?? []).OfType<JsonObject>().FirstOrDefault(l => string.Equals(EntityJson.Str(l["name"]), name, StringComparison.OrdinalIgnoreCase)) is { } found
           && EntityJson.Str(found["field"]) is { } field && !RecordLookupPaths.IsPath(found[RecordLookupPaths.Property]) && found[RecordLookupVia.Property] is null
           && RecordLookups.LabelFor(found["label"], culture) is { Length: > 0 } label && EntityLabel.IsTemplate(label) && RecordLookups.IsLabel(label) && !RecordLookups.Names(label).Any(RecordLookups.IsPath)
            ? (found, field, label) : null;

    /// <summary>The SQL value of the column for the rows of <paramref name="type"/>; null when the grid has no such column or the reader may not see every label of it.</summary>
    public static async Task<string?> SqlAsync(IServiceProvider services, RecordType type, JsonArray? lookups, string name, IReadOnlyCollection<string> readable, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        if (Of(lookups, name, culture) is not { } column || !readable.Contains(column.Field) || type.Field(column.Field) is not { Type: "lookup", Target: { } targetKey } lookup)
            return null;
        var names = RecordLookups.Names(column.Label);
        var own = RecordSql.Column(type, column.Field);
        if (RecordEntityLookups.EntityName(targetKey) is { } entity)
        {
            if (!RecordLookups.UnderGrid(column.Lookup) && !ModelLabelWith.Covers(lookup, entity, names)) return null;
            if (RecordWhere.EntityKeyTable(entity) is not { } table || names.Any(n => !table.Columns.ContainsKey(n))) return null;
            var mapped = services.GetRequiredService<PEMSDbContext>().Model.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == entity);
            if (mapped is null || names.Any(n => mapped.FindProperty(n)?.ClrType != typeof(string))) return null;
            var row = own.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." + own : own;
            return $"(SELECT TOP (1) {Text(column.Label, n => "e_s." + table.Columns[n])} FROM {table.Table} e_s WHERE e_s.{table.Key} = {row})";
        }
        if (!RecordSql.IsModelKey(targetKey, out _, out _) || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is not { } model
            || await RecordAccess.ReaderAsync(services, model, EntityJson.Str(column.Lookup[RecordAccess.Permission]), roles, ct) is not { RowAccess: null } target
            || names.Any(n => RecordFields.Of(target, n) is not { IsText: true }) || names.Any(n => target.HiddenFrom(roles).Contains(n))) return null;
        string Value(int i) => "[v" + i.ToString(CultureInfo.InvariantCulture) + "]";
        var read = string.Join(", ", names.Select((n, i) => RecordFields.Shown(target, n, culture) + " AS " + Value(i)));
        return $"(SELECT TOP (1) {Text(column.Label, n => "t." + Value(names.ToList().IndexOf(n)))} FROM (SELECT {RecordSql.Sys(target, "id")} AS [k], {read} FROM {RecordSql.Quoted(target.Key)}) t WHERE t.[k] = {own})";
    }

    /// <summary>
    /// The SQL text of a template over the columns of one row (<paramref name="column"/>: the SQL of a name), by the rule of <see cref="EntityLabel.Format"/>: a blank part is dropped with the text
    /// that joins it to the part before it, the text before the first and after the last part stays only with that part, and nothing at all is NULL. The text between the parts is quoted. Pure.
    /// </summary>
    public static string Text(string label, Func<string, string> column)
    {
        var parts = Part.Matches(label);
        var values = parts.Select(m => column(m.Groups[1].Value)).ToList();
        string Shown(int i) => $"LTRIM(RTRIM({values[i]})) <> N''";
        var pieces = new List<string>();
        for (var i = 0; i < parts.Count; i++)
        {
            var from = i == 0 ? 0 : parts[i - 1].Index + parts[i - 1].Length;
            var joining = label[from..parts[i].Index];
            var inside = new List<string>();
            if (joining.Length > 0) inside.Add(i == 0 ? Quote(joining) : $"CASE WHEN {string.Join(" OR ", Enumerable.Range(0, i).Select(Shown))} THEN {Quote(joining)} ELSE N'' END");
            inside.Add(values[i]);
            if (i == parts.Count - 1 && label[(parts[i].Index + parts[i].Length)..] is { Length: > 0 } after) inside.Add(Quote(after));
            pieces.Add($"CASE WHEN {Shown(i)} THEN {(inside.Count == 1 ? inside[0] : "CONCAT(" + string.Join(", ", inside) + ")")} ELSE N'' END");
        }
        return $"NULLIF({(pieces.Count == 1 ? pieces[0] : "CONCAT(" + string.Join(", ", pieces) + ")")}, N'')";
    }

    private static string Quote(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
}
