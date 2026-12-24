using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (wave 2g): the rows of the models read and written by server code (<see cref="IRecordRows"/>, <see cref="IRecordCreator"/>), kept in memory by record type, so a service is checked
/// against rows the test hands it (the model's own rules and SQL are checked on a running main). The where grammar is the part the services use: a field to a value, <c>in</c>, <c>ne</c>, <c>null</c>,
/// <c>$or</c> and <c>is-active</c>. A created row gets the next id and a <c>created-at</c> stamp.
/// </summary>
public sealed class FakeRecordRows : IRecordRows, IRecordCreator
{
    public Dictionary<string, List<Dictionary<string, object?>>> Rows { get; } = new(StringComparer.Ordinal);
    public List<(string Type, string Operation, int? Id)> Calls { get; } = new();
    public string? Refusal { get; set; }

    public Dictionary<string, object?> Add(string type, int id, params (string Field, object? Value)[] values)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = id };
        foreach (var (field, value) in values) row[field] = value;
        if (!Rows.TryGetValue(type, out var list)) Rows[type] = list = new();
        list.Add(row);
        return row;
    }

    /// <summary>The record type each role stands for, as the shipped module definitions name it (settings.roles).</summary>
    public Dictionary<string, string> Roles { get; } = new() { ["vendor-document"] = "vdr.item", ["ai-link"] = "reliability.engineering-relationship", ["vendor-submission"] = "vdr.submission", ["vendor"] = "core.vendor" };

    public Task<string> RecordTypeOfAsync(string role, CancellationToken ct = default) => Task.FromResult(Roles[role]);

    public async Task<int> IdByTitleAsync(string role, string title, CancellationToken ct = default) => (await FindOrCreateByTitleAsync(Roles[role], title, null, ct)).Id ?? throw new InvalidOperationException(Refusal);

    private IEnumerable<Dictionary<string, object?>> Of(string type, JsonObject? where) => (Rows.TryGetValue(type, out var list) ? list : []).Where(r => Matches(r, where));

    private static bool Matches(Dictionary<string, object?> row, JsonObject? where)
    {
        foreach (var (name, condition) in where ?? [])
        {
            if (name == "$or") { if (!(condition as JsonArray ?? []).OfType<JsonObject>().Any(g => Matches(row, g))) return false; continue; }
            var value = row.GetValueOrDefault(name);
            if (condition is JsonObject ops)
            {
                foreach (var (op, operand) in ops)
                {
                    var ok = op switch
                    {
                        "in" => (operand as JsonArray ?? []).Any(o => Same(value, o)),
                        "notIn" => !(operand as JsonArray ?? []).Any(o => Same(value, o)),
                        "ne" => !Same(value, operand),
                        "gt" => value is not null && Convert.ToInt64(value, CultureInfo.InvariantCulture) > operand!.GetValue<int>(),
                        "null" => (value is null) == (operand is JsonValue v && v.TryGetValue<bool>(out var b) && b),
                        _ => throw new NotSupportedException("The fake rows do not know the operator " + op)
                    };
                    if (!ok) return false;
                }
            }
            else if (!Same(value, condition)) return false;
        }
        return true;
    }

    private static bool Same(object? value, JsonNode? node)
    {
        if (node is null) return value is null;
        if (value is null) return false;
        var json = node.AsValue();
        if (json.TryGetValue<bool>(out var b)) return value is bool vb && vb == b;
        if (json.TryGetValue<int>(out var i)) return value is not string && Convert.ToInt64(value, CultureInfo.InvariantCulture) == i;
        return string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), json.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public Task<List<Dictionary<string, object?>>> RowsAsync(string recordType, IReadOnlyCollection<string> fields, JsonObject? where = null, string? sort = null, int take = 1000,
        (string Text, IReadOnlyCollection<string> Fields)? search = null, CancellationToken ct = default)
    {
        var rows = Of(recordType, where).ToList();
        if (search is { } s) rows = rows.Where(r => s.Fields.Any(f => Convert.ToString(r.GetValueOrDefault(f))?.Contains(s.Text, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        if (sort is not null)
        {
            var field = sort.TrimStart('-');
            IOrderedEnumerable<Dictionary<string, object?>> ordered = sort.StartsWith('-') ? rows.OrderByDescending(r => r.GetValueOrDefault(field)) : rows.OrderBy(r => r.GetValueOrDefault(field));
            rows = ordered.ToList();
        }
        var names = fields.Append("id").ToList();
        return Task.FromResult(rows.Take(take).Select(r => names.ToDictionary(n => n, n => r.GetValueOrDefault(n), StringComparer.OrdinalIgnoreCase)).ToList());
    }

    public async Task<List<Dictionary<string, object?>>> RowsByAsync(string recordType, IReadOnlyCollection<string> fields, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default)
    {
        var asked = where is null ? new JsonObject() : (JsonObject)where.DeepClone();
        asked[field] = new JsonObject { ["in"] = new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()) };
        return await RowsAsync(recordType, fields, asked, null, int.MaxValue, null, ct);
    }

    public Task<int> CountAsync(string recordType, JsonObject? where = null, CancellationToken ct = default) => Task.FromResult(Of(recordType, where).Count());

    public Task<Dictionary<int, int>> CountByAsync(string recordType, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default)
        => Task.FromResult(values.Distinct().ToDictionary(v => v, v => Of(recordType, where).Count(r => r.GetValueOrDefault(field) is { } f && Convert.ToInt32(f, CultureInfo.InvariantCulture) == v)));

    public Task<string?> UpdateAsync(string recordType, int id, IReadOnlyDictionary<string, object?> changes, string? userName = null, CancellationToken ct = default)
    {
        Calls.Add((recordType, "update", id));
        if (Refusal is not null) return Task.FromResult<string?>(Refusal);
        var row = Rows.GetValueOrDefault(recordType)?.FirstOrDefault(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture) == id);
        if (row is null) return Task.FromResult<string?>("no such row");
        foreach (var (k, v) in changes) row[k] = v;
        return Task.FromResult<string?>(null);
    }

    public Task<RecordCreateResult> CreateAsync(string recordType, IReadOnlyDictionary<string, object?> values, string? userName = null, IReadOnlyCollection<string>? roles = null, CancellationToken ct = default)
    {
        Calls.Add((recordType, "create", null));
        if (Refusal is not null) return Task.FromResult(new RecordCreateResult(null, Refusal));
        var id = (Rows.GetValueOrDefault(recordType)?.Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max() ?? 0) + 1;
        var row = Add(recordType, id);
        foreach (var (k, v) in values) row[k] = v;
        row["created-at"] = DateTime.Now;
        return Task.FromResult(new RecordCreateResult(id, null));
    }

    /// <summary>SCRUM-1350: the row whose <c>name</c> holds the title (any case), else a new one.</summary>
    public Task<RecordCreateResult> FindOrCreateByTitleAsync(string recordType, string title, string? userName = null, CancellationToken ct = default)
    {
        var found = Rows.GetValueOrDefault(recordType)?.FirstOrDefault(r => string.Equals(r.GetValueOrDefault("name") as string, title.Trim(), StringComparison.OrdinalIgnoreCase));
        return found is not null
            ? Task.FromResult(new RecordCreateResult(Convert.ToInt32(found["id"], CultureInfo.InvariantCulture), null))
            : CreateAsync(recordType, new Dictionary<string, object?> { ["name"] = title.Trim() }, userName, null, ct);
    }
}
