using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class CalibrationHistoryConfiguration() : Mapping<CalibrationHistory>(builder =>
{
    builder.Restrict(x => x.Instrument);

    builder.RestrictBy(x => x.Technician, x => x.TechnicianEmployeeId);
});
