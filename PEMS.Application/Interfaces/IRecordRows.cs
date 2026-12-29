using System.Text.Json.Nodes;

namespace PEMS.Application.Interfaces;

/// <summary>The rows of a model read and changed by server code that still runs a step of its own (an old service), by the model's field names.</summary>
public interface IRecordRows
{
    /// <summary>The rows (at most <paramref name="take"/>) of <paramref name="recordModel"/> that <paramref name="where"/> keeps, with <paramref
    /// name="fields"/>
    /// (and <c>id</c>), ordered by <paramref name="sort"/> (a field, <c>-field</c> for descending; else by id).</summary>
    Task<List<Dictionary<string, object?>>> RowsAsync(string recordModel, IReadOnlyCollection<string> fields, JsonObject? where = null, string? sort = null,
        int take = 1000, (string Text, IReadOnlyCollection<string> Fields)? search = null, CancellationToken ct = default);

    /// <summary>The rows of <paramref name="recordModel"/> whose field <paramref name="field"/> (a lookup, a whole number or <c>id</c>) is one of
    /// <paramref name="values"/> (any number of them, read in groups) and that <paramref name="where"/> keeps.</summary>
    Task<List<Dictionary<string, object?>>> RowsByAsync(string recordModel, IReadOnlyCollection<string> fields, string field, IReadOnlyCollection<int> values,
        JsonObject? where = null, CancellationToken ct = default);

    /// <summary>How many rows of <paramref name="recordModel"/> <paramref name="where"/> keeps.</summary>
    Task<int> CountAsync(string recordModel, JsonObject? where = null, CancellationToken ct = default);

    /// <summary>Changes the row <paramref name="id"/> of <paramref name="recordModel"/> with the write steps of the model; null when it was written, else the
    /// refusal text.</summary>
    Task<string?> UpdateAsync(string recordModel, int id, IReadOnlyDictionary<string, object?> changes, string? userName = null,
        CancellationToken ct = default);
}
