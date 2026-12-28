using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>یک کلاس پیکربندی جدا به‌ازای هر Entity، نه پیکربندی داخل DbContext.</summary>
public sealed class VendorConfiguration() : Mapping<Vendor>(builder =>
{
    builder.Property(x => x.RiskScore)
        .HasPrecision(5, 4);
});
