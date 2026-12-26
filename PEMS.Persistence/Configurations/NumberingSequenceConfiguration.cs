using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class NumberingSequenceConfiguration() : Mapping<NumberingSequence>(builder =>
{
    builder.Length(50, x => x.DocumentType);
    builder.Length(100, x => x.ScopeKey);
    builder.Length(20, x => x.Prefix);

    builder.HasIndex(x => new { x.DocumentType, x.ScopeKey }).IsUnique();
});
