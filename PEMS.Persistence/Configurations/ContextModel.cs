using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// The relations, unique indexes and precisions of the entities that have no configuration class of their own, or that several areas share. It runs after the classes, so what stands here wins.
/// A reference refuses the delete of its row (Restrict) unless the row is a part of the one it points at (Cascade).
/// </summary>
internal static class ContextModel
{
    public static void Apply(ModelBuilder model)
    {
        // the old users table, from before Identity: the set is LegacyUsers because Identity has a Users of its own
        model.Entity<User>().ToTable("Users");

        model.Entity<RolePermission>().HasIndex(x => new { x.RoleName, x.ModuleName }).IsUnique();

        // SCRUM-1398: the authenticator key and the recovery codes of Identity, and the key of a sign-in elsewhere
        model.Entity<IdentityUserToken<int>>().Property(x => x.Value).IsSecret();
        model.Entity<IdentityUserLogin<int>>().Property(x => x.ProviderKey).IsSecret();

        Documents(model);
        Barcodes(model);
        Assets(model);
        Work(model);
        Permits(model);
        PermitWork(model);
    }

    private static void Documents(ModelBuilder model)
    {
        // The row version of the base class is a concurrency token only here (and in the documents that inherit from it): two approvals at the same time, the second is refused.
        model.Entity<Document>().Property(x => x.RowVersion).IsRowVersion();

        model.Entity<Transmittal>().Restrict(x => x.Project, x => x.SentBy, x => x.SupersedesTransmittal);
        model.Entity<TransmittalItem>().Restrict(x => x.Document)
            .HasOne(x => x.Transmittal).WithMany(x => x.Items).HasForeignKey(x => x.TransmittalId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<TransmittalRecipient>()
            .HasOne(x => x.Transmittal).WithMany(x => x.Recipients).HasForeignKey(x => x.TransmittalId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MaterialRequisitionItem>()
            .HasOne(x => x.MR).WithMany(x => x.Items).HasForeignKey(x => x.MRId).OnDelete(DeleteBehavior.Cascade);

        model.Entity<AIExtractedTag>().Restrict(x => x.LinkedEquipment, x => x.CreatedTag, x => x.ReviewedBy).Precision(5, 4, x => x.Confidence)
            .HasOne(x => x.Attachment).WithMany(x => x.ExtractedTags).HasForeignKey(x => x.AttachmentId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<AIExtractedSpecification>().Restrict(x => x.ReviewedBy).Precision(5, 4, x => x.Confidence)
            .HasOne(x => x.Attachment).WithMany(x => x.ExtractedSpecifications).HasForeignKey(x => x.AttachmentId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<AIDocumentClassification>().Restrict(x => x.Attachment).Precision(5, 4, x => x.ConfidenceScore)
            .HasOne(x => x.Document).WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<DocumentTagLink>().Restrict(x => x.EquipmentTag).Precision(5, 4, x => x.Confidence)
            .HasOne(x => x.Document).WithMany(x => x.TagLinks).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<DocumentAttachment>().Restrict(x => x.IntakeProject, x => x.UploadedBy).Precision(5, 4, x => x.AIConfidence)
            .HasOne(x => x.Document).WithMany(x => x.Attachments).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);

        model.Entity<DocumentRevision>().Restrict(x => x.Reviewer, x => x.CreatedBy, x => x.SupersededRevision)
            .HasOne(x => x.Document).WithMany(x => x.Revisions).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        // no document has the same revision number twice, also when two people make a revision at the same time
        model.Entity<DocumentRevision>().HasIndex(x => new { x.DocumentId, x.RevisionNo }).IsUnique();
        model.Entity<DocumentWorkflow>()
            .HasOne(x => x.Document).WithMany(x => x.Workflows).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);

        model.Entity<DisciplineTask>().Restrict(x => x.Discipline, x => x.Project, x => x.ResponsibleEmployee);
        model.Entity<ManufacturerDataBook>().Restrict(x => x.Equipment, x => x.Vendor, x => x.Po, x => x.Project);
        model.Entity<MDBDocument>().Restrict(x => x.Document)
            .HasOne(x => x.MDB).WithMany(x => x.Documents).HasForeignKey(x => x.MDBId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>A code is used once, and a target has one active code at most: the database refuses a second one also in a race. A replaced code stays, so its chain (both ways) refuses a delete.</summary>
    private static void Barcodes(ModelBuilder model)
    {
        var barcode = model.Entity<BarcodeIdentity>();
        barcode.HasIndex(x => x.Code).IsUnique();
        barcode.HasIndex(x => new { x.TargetType, x.TargetId, x.Status }).IsUnique().HasFilter("[Status] = 'Active'");
        barcode.Restrict(x => x.CreatedBy, x => x.DisabledBy, x => x.RevokedBy, x => x.ReplacedByBarcodeIdentity, x => x.ReplacesBarcodeIdentity);
    }

    /// <summary>A deleted location or parent would leave its equipment without a place, so it is refused.</summary>
    private static void Assets(ModelBuilder model)
    {
        model.Entity<FunctionalLocation>().HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Asset>().HasOne(x => x.FunctionalLocationRef).WithMany().HasForeignKey(x => x.FunctionalLocationId).OnDelete(DeleteBehavior.Restrict);
        var equipment = model.Entity<Equipment>();
        equipment.HasOne(x => x.FunctionalLocationRef).WithMany().HasForeignKey(x => x.FunctionalLocationId).OnDelete(DeleteBehavior.Restrict);
        equipment.HasOne(x => x.ParentEquipment).WithMany(x => x.ChildEquipments).HasForeignKey(x => x.ParentEquipmentId).OnDelete(DeleteBehavior.Restrict);

        // An equipment has one instrument profile and one mechanical profile at most, and a mechanical profile one rotating and one static part. Rows without an equipment are not limited.
        model.Entity<Instrument>().Precision(18, 3, x => x.RangeMin, x => x.RangeMax, x => x.AlarmSetpoint, x => x.TripSetpoint).HasIndex(x => x.EquipmentId).IsUnique();
        model.Entity<MechanicalEquipment>().Precision(18, 3, x => x.DesignPressure, x => x.DesignTemperature, x => x.OperatingPressure, x => x.OperatingTemperature)
            .HasIndex(x => x.EquipmentId).IsUnique();
        model.Entity<RotatingEquipment>().Precision(18, 3, x => x.FlowRate, x => x.Head, x => x.PowerKW).HasIndex(x => x.MechanicalEquipmentId).IsUnique();
        model.Entity<StaticEquipment>().Precision(18, 3, x => x.DesignPressure, x => x.DesignTemperature, x => x.Volume).HasIndex(x => x.MechanicalEquipmentId).IsUnique();

        model.Entity<Alarm>().Precision(18, 3, x => x.SetPoint);
        model.Entity<Cable>().Precision(18, 3, x => x.Length);
        model.Entity<ElectricalEquipment>().Precision(18, 3, x => x.PowerKW, x => x.RatedCurrent, x => x.Voltage);
        model.Entity<EquipmentDatasheet>().Precision(18, 3, x => x.DesignPressure, x => x.DesignTemperature, x => x.OperatingPressure, x => x.OperatingTemperature);
        model.Entity<PipingLine>().Precision(18, 3, x => x.DesignPressure, x => x.DesignTemperature);
        model.Entity<PipeSpecification>().Precision(18, 3, x => x.DesignPressure, x => x.DesignTemperature);
    }

    /// <summary>A request, an order and a plan name other records only where they apply; none of them goes while it is named.</summary>
    private static void Work(ModelBuilder model)
    {
        model.Entity<MaintenancePlan>().Restrict(x => x.JobPlan, x => x.MaintenanceStrategy);
        model.Entity<WorkRequest>().Restrict(x => x.Equipment, x => x.Asset, x => x.FunctionalLocation, x => x.SuggestedDiscipline,
            x => x.RequestedBy, x => x.ReviewedBy, x => x.ApprovedBy, x => x.LinkedWorkOrder);
        model.Entity<WorkOrder>().Restrict(x => x.SourceWorkRequest).Precision(18, 2, x => x.ContractorCost);
        model.Entity<MaintenanceHistory>().Restrict(x => x.WorkOrder).Precision(18, 2, x => x.Cost).Precision(18, 3, x => x.DurationHours);
        model.Entity<MaintenanceSpareUsage>().Restrict(x => x.WorkOrder, x => x.MaterialItem).Precision(18, 3, x => x.Quantity).Precision(18, 2, x => x.UnitCost, x => x.TotalCost);
        model.Entity<FailureRecord>().Restrict(x => x.WorkOrder).Precision(18, 3, x => x.DowntimeHours);
        model.Entity<InspectionRecord>().Precision(18, 4, x => x.MeasurementValue, x => x.LowerLimit, x => x.UpperLimit);
        model.Entity<InspectionChecklist>().Restrict(x => x.InspectionRecord);

        // The people that are not internal name a vendor. The default of the column gives the rows from before it the value the class gives a new one.
        var employee = model.Entity<Employee>();
        employee.HasOne(x => x.VendorRef).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        employee.Property(x => x.PersonnelType).HasDefaultValue("Internal");
        model.Entity<EmployeeAreaScope>().Restrict(x => x.Employee);
    }

    private static void Permits(ModelBuilder model)
    {
        model.Entity<Permit>().Restrict(x => x.Equipment, x => x.FunctionalLocation, x => x.WorkOrder,
            x => x.RequestedByEmployee, x => x.PermitIssuerEmployee, x => x.PermitReceiverEmployee);
        model.Entity<PermitStatusHistory>().Restrict(x => x.Permit, x => x.ChangedBy);
        model.Entity<PermitApprovalCompetencyRequirement>().Restrict(x => x.RequiredCertification, x => x.RequiredQualification);
        model.Entity<ExecutionGateDecision>().Restrict(x => x.Permit, x => x.ActorEmployee);

        // these two belong to the user who signed in, not to an employee
        model.Entity<WebAuthnCredential>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<PermitApprovalAuditRecord>().Restrict(x => x.Permit, x => x.CredentialReference)
            .HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>What stands next to a permit: isolation points, gas tests, conflicts of two permits, and the handover of a shift.</summary>
    private static void PermitWork(ModelBuilder model)
    {
        model.Entity<IsolationPoint>().Restrict(x => x.Permit, x => x.Equipment, x => x.Asset, x => x.FunctionalLocation,
            x => x.IsolatedByEmployee, x => x.VerifiedByEmployee, x => x.DeisolatedByEmployee);
        model.Entity<IsolationStatusHistory>().Restrict(x => x.IsolationPoint, x => x.ChangedBy);

        model.Entity<GasTest>().Restrict(x => x.Permit, x => x.Equipment, x => x.FunctionalLocation, x => x.TesterEmployee);
        model.Entity<GasReading>().HasOne(x => x.GasTest).WithMany(x => x.Readings).HasForeignKey(x => x.GasTestId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<GasTestStatusHistory>().Restrict(x => x.GasTest, x => x.ChangedBy);

        model.Entity<SimopsConflict>().Restrict(x => x.PermitA, x => x.PermitB,
            x => x.RaisedByEmployee, x => x.AssessedByEmployee, x => x.ResolvedByEmployee, x => x.AcceptedByEmployee);
        model.Entity<SimopsConflictStatusHistory>().Restrict(x => x.SimopsConflict, x => x.ChangedBy);

        model.Entity<ShiftHandover>().Restrict(x => x.OutgoingEmployee, x => x.IncomingEmployee);
        model.Entity<ShiftHandoverItem>().HasOne(x => x.ShiftHandover).WithMany(x => x.Items).HasForeignKey(x => x.ShiftHandoverId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ShiftHandoverStatusHistory>().Restrict(x => x.ShiftHandover, x => x.ChangedBy);
    }
}
