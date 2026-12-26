using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class QCDisciplineConfiguration() : Mapping<QCDiscipline>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class InspectionTestPlanConfiguration() : Mapping<InspectionTestPlan>(builder =>
{
    builder.Length(100, x => x.ITPNumber);
    builder.Length(300, x => x.Title);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => new { x.ProjectId, x.ITPNumber, x.Revision }).IsUnique();

    builder.Restrict(x => x.QCDiscipline, x => x.Equipment, x => x.ProcurementPackage, x => x.Contract);

    builder.HasMany(x => x.LineItems)
        .WithOne(x => x.InspectionTestPlan)
        .HasForeignKey(x => x.InspectionTestPlanId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class ITPLineItemConfiguration() : Mapping<ITPLineItem>(builder =>
{
    builder.Length(300, x => x.Activity);
    builder.Length(5, x => x.InspectionCategory);
    builder.Length(30, x => x.Status);

    builder.Restrict(x => x.QCDiscipline);

    builder.HasIndex(x => new { x.InspectionTestPlanId, x.SequenceNo });
});

public sealed class NonConformanceReportConfiguration() : Mapping<NonConformanceReport>(builder =>
{
    builder.Length(100, x => x.NCRNumber);
    builder.Length(20, x => x.Severity);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => new { x.ProjectId, x.NCRNumber }).IsUnique();

    builder.Restrict(x => x.QCDiscipline, x => x.Equipment, x => x.ITPLineItem, x => x.InspectionRecord);
});
