using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>The relations, unique indexes and precisions of the entities that have no configuration class of their own, or that several areas share. It runs
/// after the classes, so what stands here wins. A reference refuses the delete of its row (Restrict) unless the row is a part of the one it points at
/// (Cascade).</summary>
internal static class ContextModel
{
    public static void Apply(ModelBuilder model)
    {
        // the old users table, from before Identity: the set is LegacyUsers because Identity has a Users of its own
        model.Entity<User>().ToTable("Users");

        // The authenticator key and the recovery codes of Identity, and the key of a sign-in elsewhere
        model.Entity<IdentityUserToken<int>>().Property(x => x.Value).IsSecret();
        model.Entity<IdentityUserLogin<int>>().Property(x => x.ProviderKey).IsSecret();

        Documents(model);
        Work(model);
        Permits(model);
        ShiftHandovers(model);
    }

    private static void Documents(ModelBuilder model)
    {
        // The row version of the base class is a concurrency token only here (and in the documents that inherit from it): two approvals at the same time,
        // the second is refused.
        model.Entity<Document>().Property(x => x.RowVersion).IsRowVersion();

        model.Entity<Transmittal>().Restrict(x => x.Project, x => x.SentBy, x => x.SupersedesTransmittal);
        model.Entity<TransmittalItem>().Restrict(x => x.Document).PartOf(x => x.Transmittal, x => x.Items);

        model.Entity<AIExtractedTag>().Restrict(x => x.LinkedEquipment, x => x.ReviewedBy).Precision(5, 4, x => x.Confidence)
            .PartOf(x => x.Attachment, x => x.ExtractedTags);
        model.Entity<DocumentAttachment>().Restrict(x => x.IntakeProject, x => x.UploadedBy).Precision(5, 4, x => x.AIConfidence)
            .RowOf(x => x.Document, x => x.Attachments);

        model.Entity<DocumentRevision>().Restrict(x => x.Reviewer, x => x.CreatedBy, x => x.SupersededRevision).RowOf(x => x.Document, x => x.Revisions);
        // no document has the same revision number twice, also when two people make a revision at the same time
        model.Entity<DocumentRevision>().HasIndex(x => new { x.DocumentId, x.RevisionNo }).IsUnique();
        model.Entity<DocumentWorkflow>().RowOf(x => x.Document, x => x.Workflows);

        model.Entity<DisciplineTask>().Restrict(x => x.Discipline, x => x.Project, x => x.ResponsibleEmployee);
    }

    /// <summary>A request, an order and an equipment name other records only where they apply; none of them goes while it is named.</summary>
    private static void Work(ModelBuilder model)
    {
        model.Entity<Equipment>().RowOf(x => x.ParentEquipment, x => x.ChildEquipments);
        model.Entity<WorkRequest>().Restrict(x => x.Equipment, x => x.Asset, x => x.SuggestedDiscipline,
            x => x.RequestedBy, x => x.ReviewedBy, x => x.ApprovedBy, x => x.LinkedWorkOrder);
        model.Entity<WorkOrder>().Restrict(x => x.SourceWorkRequest).Precision(18, 2, x => x.ContractorCost);

        // The people that are not internal name a vendor. The default of the column gives the rows from before it the value the class gives a new one.
        var employee = model.Entity<Employee>();
        employee.HasOne(x => x.VendorRef).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        employee.Property(x => x.PersonnelType).HasDefaultValue("Internal");
    }

    private static void Permits(ModelBuilder model)
    {
        model.Entity<Permit>().Restrict(x => x.Equipment, x => x.WorkOrder,
            x => x.RequestedByEmployee, x => x.PermitIssuerEmployee, x => x.PermitReceiverEmployee);

        model.Entity<WebAuthnCredential>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ShiftHandovers(ModelBuilder model)
    {
        model.Entity<ShiftHandover>().Restrict(x => x.OutgoingEmployee, x => x.IncomingEmployee);
        model.Entity<ShiftHandoverItem>().RowOf(x => x.ShiftHandover, x => x.Items);
        model.Entity<ShiftHandoverStatusHistory>().Restrict(x => x.ShiftHandover, x => x.ChangedBy);
    }
}
