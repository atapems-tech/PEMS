using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-591: one grant per definition and role.</summary>
public sealed class DefinitionGrantConfiguration() : Mapping<DefinitionGrant>(builder =>
{
    builder.HasIndex(x => new { x.Kind, x.DefinitionKey, x.RoleName }).IsUnique();
    builder.Length(40, x => x.Kind);
    builder.Length(120, x => x.DefinitionKey);
    builder.Length(256, x => x.RoleName);
    builder.Length(10, x => x.Effect);
    builder.Length(500, x => x.Reason);
    builder.Length(200, x => x.CreatedBy);
});
