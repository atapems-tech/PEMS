using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class CorrespondentPartyConfiguration() : Mapping<CorrespondentParty>(builder =>
{
    builder.Restrict(x => x.Vendor);
    builder.HasIndex(x => x.Name);
});

public sealed class LetterLinkConfiguration() : Mapping<LetterLink>(builder =>
{
    builder.PartOf(x => x.Letter, x => x.Links);
    builder.HasIndex(x => new { x.LetterId, x.LinkType, x.TargetId }).IsUnique();
    builder.HasIndex(x => new { x.LinkType, x.TargetId });
});
