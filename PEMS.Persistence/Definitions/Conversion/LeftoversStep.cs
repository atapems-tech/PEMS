using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>What a new installation does not have goes into the archive (<see cref="Archive"/>): the definitions of earlier versions that are served no more,
/// with their history, and the own table of each model among them. It runs after this version is shipped. A definition a person made, changed or published a
/// version of is not touched, nor one this version ships, nor a model a published definition names.</summary>
public sealed class LeftoversStep(IReadOnlyList<ShippedDefinition> package, string name = "leftovers") : ConversionStep(name)
{
    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        if (!await Archive.IsOpenAsync(Db, ct)) return "Nothing archived: the login of the database may not make the schema [archive].";
        var (rows, tables) = (await RowsAsync(ct), 0);
        foreach (var model in rows.Where(r => r.Kind == SlugKinds.Model && r.Key.Count(c => c == '.') == 1).Select(r => r.Key.Split('.')))
            if (model.All(Slug.IsValid) && await Archive.TableAsync(Db, Name, model[0], model[1], ct)) tables++;
        if (rows.Count > 0)
        {
            var ids = string.Join(',', rows.Select(r => r.Id));
            await Archive.RowsAsync<DefinitionReference>(Db, Name,
                $"[FromVersionId] IN (SELECT [DefinitionVersionId] FROM [dbo].[DefinitionVersions] WHERE [DefinitionId] IN ({ids}))", ct);
            await Archive.RowsAsync<DefinitionVersion>(Db, Name, $"[DefinitionId] IN ({ids})", ct);
            await Archive.RowsAsync<Definition>(Db, Name, $"[DefinitionId] IN ({ids})", ct);
        }
        return $"{rows.Count} definition(s) and {tables} table(s) of earlier versions archived.";
    }

    /// <summary>The definitions that are left over.</summary>
    public async Task<IReadOnlyList<(int Id, string Kind, string Key)>> RowsAsync(CancellationToken ct, PEMSDbContext? of = null)
    {
        const string product = "system";
        var db = of ?? Db;
        var shipped = package.Select(d => (d.Kind, d.Key, d.AppKey)).ToHashSet();
        var unread = (await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId == null && d.Origin == DefinitionOrigin.System && !d.IsCustomized
                && (d.CreatedBy == null || d.CreatedBy == product)
                && !d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated
                    || (v.CreatedBy != null && v.CreatedBy != product) || (v.PublishedBy != null && v.PublishedBy != product)))
            .Select(d => new { d.DefinitionId, d.Kind, d.Key, d.AppKey }).ToListAsync(ct)).Where(d => !shipped.Contains((d.Kind, d.Key, d.AppKey))).ToList();
        var published = unread.All(d => d.Kind != SlugKinds.Model) ? []
            : await db.Definitions.AsNoTracking().Where(d => d.PublishedVersionId != null).Select(d => d.PublishedVersion!.PayloadJson).ToListAsync(ct);
        return unread.Where(d => d.Kind != SlugKinds.Model || !published.Any(p => p.Contains($"\"{d.Key}\"", StringComparison.Ordinal)))
            .Select(d => (d.DefinitionId, d.Kind, d.Key)).ToList();
    }
}
