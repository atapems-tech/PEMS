using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-40: one scheme per document type.</summary>
public sealed class NumberingSchemeConfiguration() : Mapping<NumberingScheme>(builder =>
{
    builder.Length(50, x => x.DocumentType);
    builder.Length(60, x => x.Pattern);
    builder.Length(20, x => x.Calendar, x => x.ResetPeriod);
    builder.Length(256, x => x.CreatedBy, x => x.ModifiedBy);

    builder.HasIndex(x => x.DocumentType).IsUnique();
});
