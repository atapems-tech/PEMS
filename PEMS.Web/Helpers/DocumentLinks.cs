using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Domain.Entities;

namespace PEMS.Web.Helpers;

/// <summary>
/// SCRUM-538: the details page of a document by its type (Documents is the shared base of the subtypes). SCRUM-1250 (wave 2g): the pages are data, the
/// <c>documentTargets</c> of the module settings
/// (<see cref="PEMS.Application.Definitions.ModuleSettings.DocumentTargets"/>): the name of the document's type to one entry or a list of entries <c>{
/// address | model, id, when }</c>, tried in order: <c>address</c> holds <c>{id}</c> once (a local path), or <c>model</c> is a model (<c>module.slug</c>)
/// whose record page is used; <c>id</c> is the property of the document that gives the id
/// (the document's own id when omitted); <c>when</c> is a property that must have a value for the entry to apply. No type is named here. A document whose
/// subtype is not an entity of the product
/// (its table is adopted by a model, so it is read as the plain <see cref="Document"/>) is found by its kind: the key <c>kind:&lt;DocumentKind&gt;</c>.
/// </summary>
/// <remarks>Each target page checks its own permissions; this only chooses the page. A type with no entry has no page (null): a link is never
/// guessed.</remarks>
public static class DocumentLinks
{
    /// <summary>The page of the stored document with this id (null: no such document, or its type has no page).</summary>
    public static async Task<string?> TargetAsync(PEMS.Persistence.Context.PEMSDbContext db, int id, IReadOnlyDictionary<string, JsonNode>? targets,
        CancellationToken ct = default)
        => Target(await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.Documents), d => d.DocumentId == id, ct), targets);

    public static string? Target(Document? document, IReadOnlyDictionary<string, JsonNode>? targets)
    {
        if (document is null || targets is null) return null;
        var keys = new List<string>();
        for (var type = document.GetType(); type is not null && type != typeof(Document) && type != typeof(object); type = type.BaseType) keys.Add(type.Name);
        if (!string.IsNullOrWhiteSpace(document.DocumentKind)) keys.Add("kind:" + document.DocumentKind);
        foreach (var key in keys)
        {
            if (!targets.TryGetValue(key, out var node)) continue;
            foreach (var entry in node is JsonArray list ? list.OfType<JsonObject>() : node is JsonObject one ? [one] : [])
            {
                var when = Str(entry["when"]);
                if (when is not null && Read(document, when) is null) continue;
                var idName = Str(entry["id"]) ?? nameof(Document.DocumentId);
                if (Read(document, idName) is not { } id) continue;
                var text = Convert.ToString(id, CultureInfo.InvariantCulture)!;
                if (Str(entry["address"]) is { } address) return address.Replace("{id}", text, StringComparison.Ordinal);
                if (Str(entry["model"])?.Split('.') is [var module, var model]) return PEMS.Web.Definitions.ModelRecords.Address(module, model) + "/" + text;
            }
            return null;
        }
        return null;
    }

    private static object? Read(Document document, string property) => document.GetType().GetProperty(property)?.GetValue(document);
    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}

/// <summary>SCRUM-1087: the page of a document as a target of the provider <c>link-to</c>.</summary>
public sealed class DocumentLinkTarget : PEMS.Web.Definitions.ILinkTarget
{
    public string Key => "document";

    public async Task<string?> PathAsync(IServiceProvider services, int id, PEMS.Web.Definitions.DataSourceRequest request, CancellationToken ct)
        => await DocumentLinks.TargetAsync(services.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>(), id,
            await PEMS.Web.Definitions.ModelLinks.TargetsAsync(services.GetRequiredService<PEMS.Application.Definitions.IDefinitionStore>(), ct), ct);
}
