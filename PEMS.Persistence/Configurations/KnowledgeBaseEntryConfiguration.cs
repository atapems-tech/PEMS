using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class KnowledgeBaseEntryConfiguration() : Mapping<KnowledgeBaseEntry>(builder =>
{
    builder.HasIndex(x => new { x.SourceType, x.SourceId });
});
