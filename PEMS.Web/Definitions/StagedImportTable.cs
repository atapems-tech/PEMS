using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>One of the two tables of the staged import (the batches, their rows).</summary>
public sealed class StagedImportTable(RecordType type)
{
    public RecordType Type => type;

    /// <summary>The table in brackets.</summary>
    public string Name { get; } = RecordSql.Quoted(type.Key);

    /// <summary>The column of a field, or of a system column by its slug, in brackets.</summary>
    public string this[string slug] => RecordSql.Column(type, slug);

    public static async Task<StagedImportTable> OfAsync(RecordTypeRegistry registry, string key, CancellationToken ct)
        => new((await registry.GetAsync(key, ct))!);   // the actions refuse without it

    public bool Has(string slug) => type.Readable(slug);

    /// <summary>What a statement sets to say who changed a row and when.</summary>
    public string Stamp(string user) => $"{RecordSql.Column(type, "updated-at")} = SYSUTCDATETIME(), {RecordSql.Column(type, "updated-by")} = {user}";

    /// <summary>The columns of a SELECT, in this order.</summary>
    public string Columns(IEnumerable<string> slugs) => string.Join(", ", slugs.Select(s => this[s]));
}
