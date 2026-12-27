using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-793: one view per list, scope and name.</summary>
public sealed class GridSavedViewConfiguration() : Mapping<GridSavedView>(builder =>
{
    builder.HasIndex(x => new { x.ViewsKey, x.ScopeKind, x.ScopeKey, x.Name }).IsUnique();
    builder.Length(100, x => x.ViewsKey, x => x.Name);
    builder.Length(10, x => x.ScopeKind);
    builder.Length(256, x => x.ScopeKey);
    builder.Property(x => x.StateJson).IsRequired();
    builder.Length(200, x => x.CreatedBy);
});
