using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class LetterTemplateConfiguration() : Mapping<LetterTemplate>(builder =>
{
    builder.HasIndex(x => new { x.IsActive, x.LetterType });
    builder.HasIndex(x => x.Name);
});
