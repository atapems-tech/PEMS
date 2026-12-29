using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class FindingConfiguration() : Mapping<Finding>(builder =>
{
    builder.HasIndex(x => x.EquipmentId)
        .HasDatabaseName("IX_Findings_EquipmentId");

    builder.HasIndex(x => x.Status)
        .HasDatabaseName("IX_Findings_Status");
});
