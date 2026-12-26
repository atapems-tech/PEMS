using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1235: data sources built from a pattern instead of a stored file. A data source key <c>{recordType}-options</c> that is not stored, where
/// <c>{recordType}</c> is a published record type, is served as the default choice list of that record type:
/// <c>{ "kind": "provider", "provider": "record-options", "parameters": { "recordType": "{recordType}" } }</c> (value <c>id</c>, label the record type's
/// title field, active rows only). A stored data source of the same key always wins, so a definition in the database or a later override is used as it is.
/// </summary>
public static class DerivedDataSources
{
    public const string Kind = "data-source";
    public const string RecordTypeKind = "record-type";
    public const string OptionsSuffix = "-options";

    /// <summary>The record type a derived key names, or null when the key does not follow the pattern.</summary>
    public static string? RecordTypeOf(string kind, string key)
        => kind == Kind && key.Length > OptionsSuffix.Length && key.EndsWith(OptionsSuffix, StringComparison.Ordinal) ? key[..^OptionsSuffix.Length] : null;

    /// <summary>The payload of the derived choice list of a record type.</summary>
    public static string OptionsPayload(string recordType)
        => new JsonObject
        {
            ["kind"] = "provider",
            ["provider"] = "record-options",
            ["parameters"] = new JsonObject { ["recordType"] = recordType }
        }.ToJsonString();

    /// <summary>The derived data source of <paramref name="key"/> for the published record type <paramref name="recordType"/>; its hash follows the record type, so a changed record type is a new version.</summary>
    public static PublishedDefinition Options(string key, string appKey, PublishedDefinition recordType)
    {
        var payload = OptionsPayload(recordType.Key);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("derived:" + payload + ":" + recordType.ContentHash))).ToLowerInvariant();
        return new PublishedDefinition(Kind, key, appKey, recordType.VersionNumber, payload, hash, recordType.TitleJson) { Module = recordType.Module };
    }
}

/// <summary>SCRUM-1235: the runtime read side with the derived data sources of <see cref="DerivedDataSources"/>; everything else is <paramref name="inner"/> as it is.</summary>
public sealed class DerivedDataSourceStore(IDefinitionStore inner) : IDefinitionStore
{
    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        if (stored is not null || DerivedDataSources.RecordTypeOf(kind, key) is not { } recordType) return stored;
        var type = await inner.GetPublishedAsync(DerivedDataSources.RecordTypeKind, recordType, appKey, ct);
        return type is null ? null : DerivedDataSources.Options(key, appKey, type);
    }

    /// <summary>Lists hold the stored definitions only: a derived data source has no row and is not shipped, exported or edited.</summary>
    public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
        => inner.ListPublishedAsync(kind, appKey, ct);
}
