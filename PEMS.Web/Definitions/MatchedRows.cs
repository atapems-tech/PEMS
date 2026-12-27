using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The rows the match sources compare with what the user typed (<c>record-similar</c>, <c>record-text-match</c>, <c>record-code-match</c>): one
/// reading, under the row access of the model.</summary>
internal static class MatchedRows
{
    /// <summary>
    /// At most <paramref name="top"/> rows with their id and <paramref name="fields"/> (a field hidden from the reader reads empty). <paramref name="narrow"/>
    /// adds a condition of the source to the where; <paramref name="order"/> is SQL that ends with a comma, before the id.
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> ReadAsync(IServiceProvider services, GridDataRequest request, RecordType type,
        IReadOnlyList<string> fields, JsonObject? where, int top,
        CancellationToken ct, Action<RecordFilter>? narrow = null, bool allRows = false, string order = "")
    {
        var (hidden, parameters) = (type.HiddenFrom(request.Roles), new List<object?>());
        var filter = new RecordFilter(type, parameters);
        if (!allRows) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        await filter.WhereAsync(services, where, request.Asked, request.UserName, ct);
        narrow?.Invoke(filter);
        var id = RecordSql.Column(type, "id");
        var selected = string.Concat(fields.Select(f => ", " + (hidden.Contains(f) ? "NULL" : RecordSql.Column(type, f))));
        var sql = $"SELECT TOP ({top.ToString(CultureInfo.InvariantCulture)}) {id}{selected} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY "
            + $"{order}{id};";
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, ["id", .. fields], ct);
        return rows.Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
    }

    /// <summary>The text of a column of a row; empty when it has none.</summary>
    public static string Text(Dictionary<string, object?> row, string field) => EntityJson.Show(RecordValues.Shown(row[field]));
}

/// <summary>A source over one model that compares its rows with one typed text: the checks, the read right and the rows are the same, <see cref="Fields"/> and
/// <see cref="Matches"/> are its own.</summary>
public abstract class TypedTextSource(IServiceScopeFactory scopes, string key)
    : DefinitionHandler(key, CatalogInputs.Of("source:" + key)), IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>The parameters that name a field, and whether each is required.</summary>
    protected abstract IReadOnlyDictionary<string, bool> Fields { get; }

    protected abstract void CheckMore(JsonObject parameters, List<DefinitionFieldError> errors);

    /// <summary>The typed text as it is compared; null reads no row.</summary>
    protected abstract string? Typed(GridDataRequest request, string? text);

    protected virtual int MaxRows => 500;
    protected virtual void Narrow(RecordFilter filter, RecordType type, GridDataRequest request, string typed) { }
    protected abstract List<Dictionary<string, object?>> Matches(GridDataRequest request, string typed, List<Dictionary<string, object?>> rows);

    protected static int Number(GridDataRequest request, string name, int fallback) => RecordLookups.Id(request.Parameters.GetValueOrDefault(name)) ?? fallback;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return;
        errors.ExpectWhere(parameters["where"], "/where");
        foreach (var (name, required) in Fields)
            if ((required || parameters[name] is not null) && !RecordSql.IsName(Str(parameters[name])))
                errors.Required("/" + name, $"{name} names a field of the model.");
        if (parameters["text"] is { } text && !(Str(text) is { } textName && RecordLookups.ColumnName.IsMatch(textName)))
            errors.WrongType("/text", "text names the request parameter that carries the typed text (letters and digits).");
        errors.ExpectRange(parameters["max"], 1, 50, "/max", "max is a whole number from 1 to 50.");
        CheckMore(parameters, errors);
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
        => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var type = (await RecordAccess.ReadGateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct)).Readable();
        if (Typed(request, request.Asked(request.Parameters.GetValueOrDefault("text") ?? "text")) is not { } typed) return ([], 0);
        var fields = Fields.Keys.Select(f => request.Parameters.GetValueOrDefault(f)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (Fields.Any(f => f.Value && request.Parameters.GetValueOrDefault(f.Key) is null) || fields.Any(f => RecordFields.Of(type, f) is null))
            throw new GridQueryException("unknown field of " + Key);
        if (fields.Any(type.HiddenFrom(request.Roles).Contains)) return ([], 0);
        var read = await MatchedRows.ReadAsync(scope.ServiceProvider, request, type, fields, request.Parameters.Json("where") as JsonObject, MaxRows, ct,
            f => Narrow(f, type, request, typed));
        var rows = Matches(request, typed, read.Where(r => RecordLookups.Id(r["id"]) is not null).ToList());
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
