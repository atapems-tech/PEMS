using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TableExtractionRowConfiguration() : Mapping<TableExtractionRow>(builder =>
{
    builder.Restrict(x => x.MatchedEquipment, x => x.ResultInstrument, x => x.ReviewedBy);

    builder.HasIndex(x => x.TagNumber);
});
