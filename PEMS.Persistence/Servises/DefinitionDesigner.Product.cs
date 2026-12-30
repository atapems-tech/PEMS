using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>An installation's own copy of a definition beside the version the product ships: what differs, one line taken over into the draft, and what a reset
/// would lose.</summary>
public sealed partial class DefinitionDesigner
{
    public async Task<(bool Success, string? Error)> TakeOverAsync(string rowId, string actor)
    {
        if (Row(rowId) is not { } row) return (false, NotARow);
        if (await ServedDefinitions.FindAsync(definitions, row.Reference) is not { } served) return (false, ServedDefinitions.Missing(row.Reference));
        if (await ProductAsync(definitions, served) is not { Product: { } product }) return (false, Say("workbench.noProductVersion"));
        var path = JsonPointer.Append(row.Pointer, row.Name);
        return await EditAsync(row.Reference, actor, "Designer: the product's " + path, root => ProductLines.Take(root, product, path) ? null : Gone);
    }

    public async Task<List<PublishSummary>> ResetSummaryAsync(string reference, string? culture = null)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { Row: { Kind: var kind, Key: var key } } served) return [];
        var (module, model) = Address(key);
        var own = await ProductAsync(definitions, served) is { Product: { } product }
            && (await ServedDefinitions.CurrentAsync(definitions, served))?.Root is { } root ? DefinitionChanges.Of(product, root, culture) : [];
        return [new(reference, kind == SlugKinds.Model ? key : "", module, model, own.Count, string.Join("\n", own.Select(c => c.Text)))];
    }

    /// <summary>The lines in which the own copy of a definition differs from the product's; none when nobody changed it.</summary>
    public static async Task<IReadOnlyList<ProductLine>> ProductLinesAsync(IDefinitionService definitions, ServedDefinition served, string? culture,
        CancellationToken ct = default)
        => served.Row.IsCustomized && await ProductAsync(definitions, served, ct) is { Product: { } product } shipped
            && (await ServedDefinitions.CurrentAsync(definitions, served, ct))?.Root is { } own ? ProductLines.Of(own, product, shipped.Before, culture) : [];

    // the shipped version, and the one the own copy was made from when the product has a newer one
    private static async Task<(JsonObject? Product, JsonObject? Before)> ProductAsync(IDefinitionService definitions, ServedDefinition served,
        CancellationToken ct = default)
    {
        if (await definitions.GetUpstreamAsync(served.Row.Id, ct) is not { Success: true, Value: { } upstream }) return default;
        async Task<JsonObject?> VersionAsync(int number) => await definitions.GetVersionAsync(served.Row.Id, number, ct) is { Success: true, Value: { } version }
            ? ServedDefinitions.Parse(served.DocumentIn(version.PayloadJson)) : null;
        return (upstream.ShippedVersion is { } shipped ? await VersionAsync(shipped) : null,
            upstream.MadeFromVersion is { } made && made != upstream.ShippedVersion ? await VersionAsync(made) : null);
    }
}
