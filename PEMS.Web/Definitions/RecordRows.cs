using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2g): <see cref="IRecordRows"/> over the record engine: the where grammar and the SQL of a record grid, without the access of a user (the caller is trusted, as the direct table read it
/// replaces was), and the write steps of the model for a change. Works in the scope of the caller (the same database context). Names no model: the record type comes from the caller.
/// </summary>
public sealed class RecordRows(IServiceProvider services) : IRecordRows
{
    private const int MaxRows = 5000;
    private const int MaxIn = 40;

    public async Task<string> RecordTypeOfAsync(string role, CancellationToken ct = default)
        => await PEMS.Application.Definitions.ModuleSettings.RoleAsync(services.GetRequiredService<PEMS.Application.Definitions.IDefinitionStore>(), role, ct);

    public async Task<int> IdByTitleAsync(string role, string title, CancellationToken ct = default)
    {
        var made = await services.GetRequiredService<IRecordCreator>().FindOrCreateByTitleAsync(await RecordTypeOfAsync(role, ct), title, null, ct);
        return made.Id ?? throw new InvalidOperationException(made.Refusal ?? $"No record of the role '{role}' could be found or made.");
    }

    private async Task<RecordType> TypeAsync(string recordType, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) ?? throw new InvalidOperationException($"The record type '{recordType}' is not defined.");

    private async Task<(string Sql, List<object?> Parameters)> FromAsync(RecordType type, JsonObject? where, CancellationToken ct, (string Text, IReadOnlyCollection<string> Fields)? search = null)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, where, null, ct), null);
        if (search is { } s)
        {
            if (RecordFields.Unknown(type, s.Fields) is { } unknown) throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
            filter.Search(s.Text, s.Fields.Where(f => RecordFields.Of(type, f)!.IsText).ToList());
        }
        return ($" FROM {RecordSql.Quoted(type.Key)}{filter.Sql}", parameters);
    }

    public async Task<List<Dictionary<string, object?>>> RowsAsync(string recordType, IReadOnlyCollection<string> fields, JsonObject? where = null, string? sort = null, int take = 1000, (string Text, IReadOnlyCollection<string> Fields)? search = null, CancellationToken ct = default)
    {
        var type = await TypeAsync(recordType, ct);
        var names = fields.Append("id").Distinct(StringComparer.Ordinal).ToList();
        if (RecordFields.Unknown(type, names.Concat(sort is null ? [] : [sort.TrimStart('-')])) is { } unknown) throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
        var (from, parameters) = await FromAsync(type, where, ct, search);
        var order = string.Join(", ", RecordGridProvider.WithId(sort is null ? [] : [RecordSql.Column(type, sort.TrimStart('-')) + (sort.StartsWith('-') ? " DESC" : " ASC")], RecordSql.Sys(type, "id")));
        var sql = $"SELECT TOP ({Math.Clamp(take, 1, MaxRows).ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", names.Select(n => RecordSql.Column(type, n)))}{from} ORDER BY {order};";
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, names, ct);
        return rows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public async Task<List<Dictionary<string, object?>>> RowsByAsync(string recordType, IReadOnlyCollection<string> fields, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default)
    {
        var result = new List<Dictionary<string, object?>>();
        foreach (var chunk in values.Distinct().Chunk(MaxIn))
        {
            var asked = where is null ? new JsonObject() : (JsonObject)where.DeepClone();
            asked[field] = new JsonObject { ["in"] = new JsonArray(chunk.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()) };
            result.AddRange(await RowsAsync(recordType, fields, asked, null, MaxRows, null, ct));
        }
        return result;
    }

    public async Task<int> CountAsync(string recordType, JsonObject? where = null, CancellationToken ct = default)
    {
        var type = await TypeAsync(recordType, ct);
        var (from, parameters) = await FromAsync(type, where, ct);
        return Convert.ToInt32(await RecordDb.ScalarAsync(services.GetRequiredService<PEMSDbContext>(), "SELECT COUNT(*)" + from + ";", parameters, ct), CultureInfo.InvariantCulture);
    }

    public async Task<Dictionary<int, int>> CountByAsync(string recordType, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default)
    {
        var type = await TypeAsync(recordType, ct);
        if (RecordFields.Unknown(type, [field]) is { } unknown) throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
        var result = values.Distinct().ToDictionary(v => v, _ => 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        foreach (var chunk in result.Keys.Chunk(MaxIn))
        {
            var (from, parameters) = await FromAsync(type, where, ct);
            var column = RecordSql.Column(type, field);
            var marks = chunk.Select(v => { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); });
            var glue = from.Contains(" WHERE ", StringComparison.Ordinal) ? " AND " : " WHERE ";
            var sql = $"SELECT {column}, COUNT(*){from}{glue}{column} IN ({string.Join(", ", marks)}) GROUP BY {column};";
            foreach (var row in await RecordDb.RowsAsync(db, sql, parameters, ["value", "count"], ct))
                result[Convert.ToInt32(row["value"], CultureInfo.InvariantCulture)] = Convert.ToInt32(row["count"], CultureInfo.InvariantCulture);
        }
        return result;
    }

    public async Task<string?> UpdateAsync(string recordType, int id, IReadOnlyDictionary<string, object?> changes, string? userName = null, CancellationToken ct = default)
    {
        var type = await TypeAsync(recordType, ct);
        var db = services.GetRequiredService<PEMSDbContext>();
        userName ??= services.GetService<ICurrentUserService>()?.UserName;   // see RecordCreator: the audit actor of server code is the signed-in user
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } current) return $"The row {id} of '{recordType}' does not exist.";
        var refused = await RecordWrites.UpdateAsync(services, db, type, id, current, new Dictionary<string, object?>(changes, StringComparer.Ordinal), userName, ct);
        if (refused is null) return null;
        var text = refused.FormError ?? refused.FieldErrors?.Values.FirstOrDefault() ?? refused.Message;
        return text is null ? "The record was refused." : text.Resolve(CultureInfo.CurrentUICulture);
    }
}
