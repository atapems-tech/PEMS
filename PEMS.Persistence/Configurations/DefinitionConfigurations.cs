using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Configurations;

/// <summary>Tables of the definition store (ADR-0010). Cascading deletes are avoided on purpose: history is never lost silently.</summary>
public sealed class DefinitionConfiguration() : Mapping<Definition>(b =>
{
    b.Length(50, x => x.Kind);
    b.Length(200, x => x.Key);
    b.Length(100, x => x.AppKey);
    b.Length(256, x => x.CreatedBy);
    b.Property(x => x.Revision).IsConcurrencyToken();
    b.HasIndex(x => new { x.AppKey, x.Kind, x.Key }).IsUnique().HasDatabaseName("UX_Definitions_AppKey_Kind_Key");
    b.HasMany(x => x.Versions).WithOne(x => x.Definition).HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict);
    b.Restrict(x => x.PublishedVersion);
});

public sealed class DefinitionVersionConfiguration() : Mapping<DefinitionVersion>(b =>
{
    b.Length(64, x => x.ContentHash);
    b.Length(500, x => x.ChangeSummary);
    b.Length(256, x => x.CreatedBy, x => x.ValidatedBy, x => x.PublishedBy);
    b.Property(x => x.Revision).IsConcurrencyToken();
    b.HasIndex(x => new { x.DefinitionId, x.VersionNumber }).IsUnique().HasDatabaseName("UX_DefinitionVersions_Definition_Number");
    b.HasIndex(x => x.DefinitionId).IsUnique().HasFilter("[Status] IN (0, 1)").HasDatabaseName("UX_DefinitionVersions_OneOpenDraft");
    b.HasIndex(x => x.ContentHash).HasDatabaseName("IX_DefinitionVersions_ContentHash");
    b.HasIndex(x => x.ChangeSetId).HasDatabaseName("IX_DefinitionVersions_ChangeSet");
    b.HasMany(x => x.References).WithOne(x => x.FromVersion).HasForeignKey(x => x.FromVersionId).OnDelete(DeleteBehavior.Cascade);
});

public sealed class DefinitionReferenceConfiguration() : Mapping<DefinitionReference>(b =>
{
    b.Length(50, x => x.ToKind, x => x.Role);
    b.Length(200, x => x.ToKey);
    b.HasIndex(x => new { x.ToKind, x.ToKey }).HasDatabaseName("IX_DefinitionReferences_Target");
});

public sealed class DefinitionStampConfiguration() : Mapping<DefinitionStamp>(b =>
{
    b.HasKey(x => x.Kind);
    b.Length(50, x => x.Kind);
    b.Property(x => x.Value).IsConcurrencyToken();
});
