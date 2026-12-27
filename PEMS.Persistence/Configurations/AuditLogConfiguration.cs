using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>The two indexes of the audit log page: Timestamp for the list without a filter, and (EntityName, Timestamp) for the list of one entity and for
/// the distinct entity names. Before them every query read the whole table (205,096 rows). No index on UserName on purpose: every change of every module
/// writes here, and that filter is rarely used.</summary>
public sealed class AuditLogConfiguration() : Mapping<AuditLog>(builder =>
{
    builder.HasIndex(x => x.Timestamp)
        .HasDatabaseName("IX_AuditLogs_Timestamp");

    builder.HasIndex(x => new { x.EntityName, x.Timestamp })
        .HasDatabaseName("IX_AuditLogs_EntityName_Timestamp");
});
