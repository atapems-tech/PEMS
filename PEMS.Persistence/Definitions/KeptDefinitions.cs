using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>What an update leaves as it is: the definitions of the product this installation changed, each with the parts that differ from the product's. The
/// editor shows both and takes the product's line by line.</summary>
public static class KeptDefinitions
{
    public static async Task<List<KeptDefinition>> ReadAsync(PEMSDbContext db, string? culture, CancellationToken ct = default)
    {
        var rows = await db.Definitions.AsNoTracking()   // only what was changed here, a few rows
            .Where(d => d.IsCustomized && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null && d.ShippedVersionId != null
                && (d.Kind == DefinitionSections.Model || d.Kind == DefinitionSections.Module))
            .Select(d => new
            {
                d.Kind, d.Key, d.TitleJson, Own = d.PublishedVersion!.PayloadJson,
                Product = d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId).Select(v => v.PayloadJson).FirstOrDefault(),
            }).ToListAsync(ct);
        string Title(string? json, string key) => TextIn(ServedDefinitions.Parse(json), culture) ?? key;
        return (from d in rows
                let parts = DefinitionMembers.Changed(d.Kind, d.Key, d.Product, d.Own).Select(c => Title((c.After ?? c.Before)!.TitleJson, c.Key)).Distinct().ToList()
                where parts.Count > 0
                let module = d.Kind == DefinitionSections.Module ? d.Key : d.Key.Split('.')[0]
                select new KeptDefinition(Title(d.TitleJson, d.Key), module, d.Kind == DefinitionSections.Model ? d.Key : "", string.Join(", ", parts)))
            .OrderBy(k => k.Title, StringComparer.CurrentCulture).ToList();
    }
}
