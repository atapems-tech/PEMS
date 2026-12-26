using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class LetterRecipientConfiguration() : Mapping<LetterRecipient>(builder =>
{
    builder.PartOf(x => x.Letter, x => x.Recipients);

    builder.Restrict(x => x.Employee, x => x.Department);
});
