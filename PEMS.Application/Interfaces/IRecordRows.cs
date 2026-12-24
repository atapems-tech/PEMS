using System.Text.Json.Nodes;

namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1250 (wave 2g): the rows of a model read and changed by server code that still runs a step of its own (an old service), by the model's field names. The caller is trusted, as the direct read
/// or write of the table it replaces was: no permission and no row access of the model are asked (the code decided that the rows are read), the model's own write rules are (<c>IRecordCreator</c> makes new
/// rows). The caller names no table: the record type is the address of a model (<c>module.model</c>), its fields are the model's field names (slugs), <c>id</c> is always there.
/// <paramref name="where"/> is the where grammar of a definition (a field to a value, or to <c>in</c>, <c>ne</c>, <c>gt</c>, <c>null</c> ...). Needs SQL Server, as every record read does.
/// </summary>
public interface IRecordRows
{
    /// <summary>The record type a module ships for <paramref name="role"/> (<c>settings.roles</c> of the module definitions): code names the role, not a module's model.</summary>
    Task<string> RecordTypeOfAsync(string role, CancellationToken ct = default);

    /// <summary>
    /// SCRUM-1350: the id of the record, of the model a module ships for <paramref name="role"/>, whose title field holds <paramref name="title"/> (trimmed, any case); when none has it the record
    /// is made with that title (<c>IRecordCreator.FindOrCreateByTitleAsync</c>: the model's defaults and write rules). For an import that names a party by its name. Throws when it cannot be made.
    /// </summary>
    Task<int> IdByTitleAsync(string role, string title, CancellationToken ct = default);

    /// <summary>The rows (at most <paramref name="take"/>) of <paramref name="recordType"/> that <paramref name="where"/> keeps, with <paramref name="fields"/> (and <c>id</c>), ordered by <paramref name="sort"/> (a field, <c>-field</c> for descending; else by id); <paramref name="search"/>: only the rows where any of its text fields contains its text.</summary>
    Task<List<Dictionary<string, object?>>> RowsAsync(string recordType, IReadOnlyCollection<string> fields, JsonObject? where = null, string? sort = null, int take = 1000, (string Text, IReadOnlyCollection<string> Fields)? search = null, CancellationToken ct = default);

    /// <summary>The rows of <paramref name="recordType"/> whose field <paramref name="field"/> (a lookup, a whole number or <c>id</c>) is one of <paramref name="values"/> (any number of them, read in groups) and that <paramref name="where"/> keeps.</summary>
    Task<List<Dictionary<string, object?>>> RowsByAsync(string recordType, IReadOnlyCollection<string> fields, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default);

    /// <summary>How many rows of <paramref name="recordType"/> <paramref name="where"/> keeps.</summary>
    Task<int> CountAsync(string recordType, JsonObject? where = null, CancellationToken ct = default);

    /// <summary>How many rows <paramref name="where"/> keeps for each of <paramref name="values"/> of the lookup (or whole-number) field <paramref name="field"/>; a value without rows is 0.</summary>
    Task<Dictionary<int, int>> CountByAsync(string recordType, string field, IReadOnlyCollection<int> values, JsonObject? where = null, CancellationToken ct = default);

    /// <summary>Changes the row <paramref name="id"/> of <paramref name="recordType"/> with the write steps of the model; null when it was written, else the refusal text.</summary>
    Task<string?> UpdateAsync(string recordType, int id, IReadOnlyDictionary<string, object?> changes, string? userName = null, CancellationToken ct = default);
}
