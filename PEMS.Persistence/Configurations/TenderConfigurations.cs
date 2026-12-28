using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TenderConfiguration() : Mapping<Tender>(builder =>
{
    builder.Restrict(x => x.ProcurementPackage, x => x.AwardedBy, x => x.Contract);

    builder.HasIndex(x => x.TenderNumber).IsUnique();
});
