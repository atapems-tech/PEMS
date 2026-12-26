using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-803: one state row per list and row key.</summary>
public sealed class ReferenceDataRowStateConfiguration() : Mapping<ReferenceDataRowState>(builder =>
{
    builder.HasIndex(x => new { x.ListKey, x.RowKey }).IsUnique();
    builder.Length(80, x => x.ListKey, x => x.RowKey);
    builder.Length(20, x => x.Owner);
    builder.Length(32, x => x.ShippedHash);
});
