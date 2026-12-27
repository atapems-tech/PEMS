using System.Globalization;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// One of the two tables of the staged import (the batches, their rows). The import names their fields by slug; a customer's own definition that still has
/// the old names (<c>rowNumber</c> for <c>row-number</c>, <c>batchId</c> for <c>batch</c>) is read and written under those.
/// </summary>
internal sealed class StagedImportTable(RecordType type)
{
    public RecordType Type => type;

    /// <summary>The table in brackets.</summary>
    public string Name { get; } = RecordSql.Quoted(type.Key);

    /// <summary>The column of a field, or of a system column by its slug, in brackets.</summary>
    public string this[string slug] => RecordSql.Column(type, NameOf(slug));

    public static async Task<StagedImportTable> OfAsync(RecordTypeRegistry registry, string key, CancellationToken ct)
        => new((await registry.GetAsync(key, ct))!);   // the actions refuse without it

    public bool Has(string slug) => type.Readable(NameOf(slug));

    /// <summary>What a statement sets to say who changed a row and when.</summary>
    public string Stamp(string user) => $"{RecordSql.Sys(type, "updatedAtUtc")} = SYSUTCDATETIME(), {RecordSql.Sys(type, "updatedBy")} = {user}";

    /// <summary>The columns of a SELECT, in this order.</summary>
    public string Columns(IEnumerable<string> slugs) => string.Join(", ", slugs.Select(s => this[s]));

    /// <summary>Values by slug under the names the definition has.</summary>
    public Dictionary<string, object?> Named(IEnumerable<KeyValuePair<string, object?>> values)
        => values.ToDictionary(v => NameOf(v.Key), v => v.Value, StringComparer.Ordinal);

    private string NameOf(string slug)
    {
        if (type.IsModel) return slug;
        var words = slug.Split('-');
        var old = words[0] + string.Concat(words.Skip(1).Select(w => char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..]));
        return type.Field(old) is null && type.Field(old + "Id") is not null ? old + "Id" : old;
    }
}
