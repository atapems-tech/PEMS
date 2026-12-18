using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (U2): the platform workflows the C# seeders built (and the Shipped/*.workflow.json documents) are flow definitions now. Each flow gives exactly the
/// workflow the old seeder made: module, context, name, every stage (name, order, type, responsible roles, strategy, mandatory, description) and every transition.
/// The expected rows below are the old seeders' values at 4f407bc8, written down, not read from the flows. The flows add a Persian stage name (nameFa) where the
/// seeder had none; an installed stage without one is no change for the shipper (see the last test).
/// </summary>
public sealed class SeededFlowParityTests
{
    public sealed record Stage(string Name, int Order, string Type, string? Roles, bool Mandatory, string? Description);
    public sealed record Step(string? From, string? To, string Action);
    public sealed record Expected(string Module, string Context, string Name, Stage[] Stages, Step[] Transitions);

    public static IEnumerable<object[]> Flows() =>
    [
        [ShippedFlows.EngineeringDocument, new Expected("EngineeringDocument", "Approval", "تایید مدرک مهندسی", [new("Check", 1, "Sequential", "SystemAdmin,EngineeringManager,EngineeringSupervisor", true, null), new("IDC", 2, "Parallel", null, false, "بازبینی بین‌دیسیپلینی موازی - صرفاً مشورتی؛ نتیجه‌اش (Approve/Comment/Reject هر دیسیپلین) هرگز به‌تنهایی وضعیت رسمی مدرک را تعیین نمی‌کند - همیشه به مرحله‌ی Approval (تصمیم سازنده/تأییدکننده‌ی مدرک) می‌رود"), new("Approval", 3, "Sequential", "SystemAdmin,EngineeringManager", true, null), new("Issue", 4, "Sequential", "SystemAdmin,EngineeringManager,DocumentController", true, null)], [new(null, "Check", "Start"), new("Check", "IDC", "Approve"), new("Check", null, "Reject"), new("IDC", "Approval", "Approve"), new("IDC", "Approval", "Reject"), new("Approval", "Issue", "Approve"), new("Approval", null, "Reject"), new("Issue", null, "Issue")])],
        [ShippedFlows.Vdr, new Expected("VendorDocument", "Review", "بازبینی مدارک وندور (VDR)", [new("DisciplineReview", 1, "Parallel", null, false, "بازبینی موازی دیسیپلین‌های مرتبط - نظرات ورودی برای تصمیم نهایی"), new("LeadReview", 2, "Sequential", "SystemAdmin,EngineeringManager,EngineeringSupervisor", true, null), new("ReturnToVendor", 3, "Sequential", "SystemAdmin,EngineeringManager,DocumentController", true, null)], [new(null, "DisciplineReview", "Start"), new("DisciplineReview", "LeadReview", "Approve"), new("DisciplineReview", "LeadReview", "Reject"), new("LeadReview", "ReturnToVendor", "AP"), new("LeadReview", "ReturnToVendor", "NC"), new("LeadReview", "ReturnToVendor", "AC"), new("LeadReview", "ReturnToVendor", "CO"), new("LeadReview", "ReturnToVendor", "RE"), new("ReturnToVendor", null, "Issue")])],
        [ShippedFlows.TechnicalQuery, new Expected("TechnicalQuery", "Response", "پاسخ‌دهی TQ/TSR/RFI", [new("PendingResponse", 1, "Sequential", null, true, null), new("PendingConfirmation", 2, "Sequential", null, true, null)], [new(null, "PendingResponse", "Start"), new("PendingResponse", "PendingConfirmation", "Respond"), new("PendingConfirmation", null, "Confirm"), new("PendingConfirmation", "PendingResponse", "Reopen")])],
        [ShippedFlows.Contract, new Expected("Contract", "Finalization", "نهایی‌سازی قرارداد (Multi-Discipline Review → Final Approval)", [new("DisciplineReview", 1, "Parallel", null, true, null), new("FinalApproval", 2, "Sequential", "ContractManager,EngineeringManager", true, null)], [new(null, "DisciplineReview", "Start"), new("DisciplineReview", "FinalApproval", "Approve"), new("DisciplineReview", null, "Reject"), new("FinalApproval", null, "Approve"), new("FinalApproval", null, "Reject")])],
        [ShippedFlows.Permit, new Expected("Permit", "PermitApproval", "تایید Permit to Work", [new("HSEReview", 1, "Sequential", "SystemAdmin,QAManager", true, null), new("MaintenanceApproval", 2, "Sequential", "SystemAdmin,MaintenanceEngineer", true, null), new("OperationsApproval", 3, "Sequential", "SystemAdmin,EngineeringManager", true, null)], [new(null, "HSEReview", "Start"), new("HSEReview", "MaintenanceApproval", "Approve"), new("HSEReview", null, "Reject"), new("MaintenanceApproval", "OperationsApproval", "Approve"), new("MaintenanceApproval", null, "Reject"), new("OperationsApproval", null, "Approve"), new("OperationsApproval", null, "Reject")])],
        [ShippedFlows.WorkOrderReview, new Expected("WorkOrder", "MultiDisciplineReview", "بازبینی چند-دیسیپلینه WorkOrder", [new("DisciplineReview", 1, "Parallel", null, false, null)], [new(null, "DisciplineReview", "Start"), new("DisciplineReview", null, "Approve"), new("DisciplineReview", null, "Reject")])],
        [ShippedFlows.IrnDisposition, new Expected("IRN", "DispositionApproval", "تایید Disposition دریافت مادی (IRN)", [new("QADispositionApproval", 1, "Sequential", "SystemAdmin,QAManager", true, null)], [new(null, "QADispositionApproval", "Start"), new("QADispositionApproval", null, "Approve"), new("QADispositionApproval", null, "Reject")])],
        [ShippedFlows.IrnHoldResolution, new Expected("IRN", "HoldResolution", "Goods receipt - Hold resolution", [new("HoldResolution", 1, "Sequential", "WH.Manager", true, null)], [new(null, "HoldResolution", "Start"), new("HoldResolution", null, "Complete"), new("HoldResolution", null, "Cancel")])],
        [ShippedFlows.MaintenanceStrategy, new Expected("CMMS", "StrategyApproval", "تایید استراتژی نگهداری (RCM)", [new("StrategyReview", 1, "Sequential", "SystemAdmin,EngineeringSupervisor,EngineeringManager", true, null)], [new(null, "StrategyReview", "Start"), new("StrategyReview", null, "Approve"), new("StrategyReview", null, "Reject")])],
        [ShippedFlows.NcrApproval, new Expected("NCR", "CriticalApproval", "تایید NCR بحرانی", [new("QAApproval", 1, "Sequential", "SystemAdmin,QAManager", true, null)], [new(null, "QAApproval", "Start"), new("QAApproval", null, "Approve"), new("QAApproval", null, "Reject")])],
        [ShippedFlows.PreProcurement, new Expected("PreProcurement", "PreProcurement", "Pre-procurement review", [new("BuyerReview", 1, "Sequential", "PRC.Buyer,PRC.Manager", true, null)], [new(null, "BuyerReview", "Start"), new("BuyerReview", null, "Complete"), new("BuyerReview", null, "Cancel")])],
        [ShippedFlows.PurchaseOrderApproval, new Expected("PurchaseOrder", "PurchaseOrderApproval", "Purchase order approval", [new("Approval", 1, "Parallel", null, true, null)], [new(null, "Approval", "Start"), new("Approval", null, "Approve"), new("Approval", null, "Reject")])],
        [ShippedFlows.WarehouseIntake, new Expected("WarehouseIntake", "WarehouseIntake", "Warehouse intake of work-order materials", [new("WarehouseIntake", 1, "Sequential", "WH.Manager,WH.Storekeeper", true, null)], [new(null, "WarehouseIntake", "Start"), new("WarehouseIntake", null, "Complete"), new("WarehouseIntake", null, "Cancel")])],
    ];

    private static ShippedWorkflow Parse(string flow)
    {
        var (workflow, problems) = ShippedWorkflow.Parse(ShippedFlows.Head(flow).PayloadJson);
        Assert.True(workflow is not null, string.Join("; ", problems));
        return workflow!;
    }

    [Theory]
    [MemberData(nameof(Flows))]
    public void The_flow_gives_the_workflow_the_seeder_made(string flow, Expected expected)
    {
        var w = Parse(flow);
        Assert.Equal((expected.Module, expected.Context, expected.Name), (w.Module, w.Context, w.Name));
        Assert.Equal(expected.Stages, w.Stages.Select(s => new Stage(s.Name, s.Order, s.StageType, s.ResponsibleRole, s.IsMandatory, s.Description)).ToArray());
        Assert.All(w.Stages, s => Assert.Equal(("AllApprovalsRequired", (int?)null, false, true, false), (s.ApprovalStrategy, s.MinimumApprovalCount, s.IsSkippable, s.IsDelegatable, s.IsEscalatable)));
        Assert.All(w.Stages, s => Assert.False(string.IsNullOrWhiteSpace(s.NameFa)));
        var names = w.Stages.ToDictionary(s => s.Key, s => s.Name);
        Assert.Equal(expected.Transitions, w.Transitions.Select(t => new Step(t.From is null ? null : names[t.From], t.To is null ? null : names[t.To], t.Action)).ToArray());
        Assert.All(w.Transitions, t => Assert.Equal((0, (string?)null, (string?)null, false), (t.Priority, t.Condition, t.Permission, t.ForbidInitiator)));
    }

    public static IEnumerable<object?[]> Keys() =>
    [
        [ShippedFlows.EngineeringDocument, EngineeringDocumentFlow.Module, EngineeringDocumentFlow.Category, null],
        [ShippedFlows.Vdr, VdrFlow.Module, VdrFlow.Category, null],
        [ShippedFlows.TechnicalQuery, TechnicalQueryFlow.Module, TechnicalQueryFlow.Category, null],
        [ShippedFlows.Contract, ContractFlow.Module, ContractFlow.Category, null],
        [ShippedFlows.Permit, PermitFlow.Module, PermitFlow.Category, null],
        [ShippedFlows.WorkOrderReview, WorkOrderReviewFlow.Module, WorkOrderReviewFlow.Category, null],
        [ShippedFlows.IrnDisposition, IrnDispositionFlow.Module, IrnDispositionFlow.Category, null],
        [ShippedFlows.IrnHoldResolution, IrnHoldResolutionFlow.Module, IrnHoldResolutionFlow.Category, IrnHoldResolutionFlow.StageName],
        [ShippedFlows.MaintenanceStrategy, MaintenanceStrategyFlow.Module, MaintenanceStrategyFlow.Category, null],
        [ShippedFlows.NcrApproval, NcrApprovalFlow.Module, NcrApprovalFlow.Category, null],
        [ShippedFlows.PreProcurement, PreProcurementFlow.Module, PreProcurementFlow.Category, PreProcurementFlow.StageName],
        [ShippedFlows.PurchaseOrderApproval, PurchaseOrderApprovalFlow.Module, PurchaseOrderApprovalFlow.Category, PurchaseOrderApprovalFlow.StageName],
        [ShippedFlows.WarehouseIntake, WarehouseIntakeFlow.Module, WarehouseIntakeFlow.Category, WarehouseIntakeFlow.StageName],
    ];

    /// <summary>The keys the module code finds a workflow by (FlowKeys.cs) are the flow's own: the flow stays the one truth.</summary>
    [Theory]
    [MemberData(nameof(Keys))]
    public void The_keys_the_module_code_uses_are_the_flow_s_own(string flow, string module, string category, string? stage)
    {
        var w = Parse(flow);
        Assert.Equal((module, category), (w.Module, w.Context));
        if (stage is not null) Assert.Contains(w.Stages, s => s.Name == stage);
    }

    [Theory]
    [MemberData(nameof(Flows))]
    public async Task A_clean_install_publishes_it_once_and_a_second_start_changes_nothing(string flow, Expected expected)
    {
        var db = PemsDbContextFactory.CreateInMemory("seeded-flow-" + Guid.NewGuid());
        var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        await ShippedFlows.ShipAsync(services, flow);
        await ShippedFlows.ShipAsync(services, flow);

        var definition = await db.WorkflowDefinitions.SingleAsync();
        Assert.Equal((expected.Module, expected.Context, expected.Name, true), (definition.Module, definition.Category, definition.Name, definition.IsActive));
        var version = await db.WorkflowVersions.SingleAsync();
        Assert.Equal("Published", version.Status);
        var stages = await db.WorkflowStages.OrderBy(s => s.StageOrder).ToListAsync();
        Assert.Equal(expected.Stages, stages.Select(s => new Stage(s.Name, s.StageOrder, s.StageType, s.ResponsibleRole, s.IsMandatory, s.Description)).ToArray());
        var names = stages.ToDictionary(s => s.WorkflowStageId, s => s.Name);
        var transitions = await db.WorkflowTransitions.OrderBy(t => t.WorkflowTransitionId).ToListAsync();
        Assert.Equal(expected.Transitions, transitions.Select(t => new Step(t.FromStageId is { } f ? names[f] : null, t.ToStageId is { } to ? names[to] : null, t.ActionType)).ToArray());
    }

    [Fact]
    public async Task A_workflow_the_customer_renamed_is_left_alone()
    {
        var db = PemsDbContextFactory.CreateInMemory("seeded-flow-" + Guid.NewGuid());
        var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        await ShippedFlows.ShipAsync(services, ShippedFlows.PreProcurement);
        (await db.WorkflowDefinitions.SingleAsync()).Name = "Our buyer review";
        await db.SaveChangesAsync();

        await ShippedFlows.ShipAsync(services, ShippedFlows.PreProcurement);

        Assert.Equal(("Our buyer review", 1), ((await db.WorkflowDefinitions.SingleAsync()).Name, await db.WorkflowVersions.CountAsync()));
    }

    [Fact]
    public async Task A_changed_flow_is_stored_as_an_upstream_draft_and_the_active_version_stays()
    {
        var db = PemsDbContextFactory.CreateInMemory("seeded-flow-" + Guid.NewGuid());
        await ShippedFlows.ShipAsync(new ServiceCollection().AddSingleton(db).BuildServiceProvider(), ShippedFlows.PreProcurement);
        var changed = Parse(ShippedFlows.PreProcurement);
        foreach (var s in changed.Stages) s.BusinessStatus ??= s.Key;   // as the applier ships it
        changed.Stages[0].ResponsibleRole = "PRC.Manager";   // the next release ships another responsible role

        var result = await new WorkflowShipper(db, new PEMS.WorkflowPlatform.Services.WorkflowDefinitionService(db)).ShipAsync(changed, ShippedWorkflowCatalog.SystemActor);

        Assert.Equal(ShipOutcome.UpstreamStored, result.Outcome);
        Assert.Single(result.Changes);
        var versions = await db.WorkflowVersions.OrderBy(v => v.VersionNumber).ToListAsync();
        Assert.Equal(new[] { ("Published", 1), ("Draft", 2) }, versions.Select(v => (v.Status, v.VersionNumber)).ToArray());
        Assert.EndsWith(WorkflowShipper.UpstreamNote, versions[1].ChangeSummary);
    }

    [Fact]
    public async Task A_stage_the_old_seeder_stored_without_a_persian_name_is_no_change_at_start()
    {
        var db = PemsDbContextFactory.CreateInMemory("seeded-flow-" + Guid.NewGuid());
        var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        await ShippedFlows.ShipAsync(services, ShippedFlows.Permit);
        foreach (var stage in await db.WorkflowStages.ToListAsync()) stage.NameFa = null;   // as the old seeder stored it
        var version = await db.WorkflowVersions.SingleAsync();
        version.ChangeSummary = null;                                                       // the seeder's version has no shipped marker
        db.Entry(version).Property(v => v.Status).OriginalValue = "Draft";                   // set-up only: lets the test rewrite the published version as the old seeder stored it
        await db.SaveChangesAsync();

        await ShippedFlows.ShipAsync(services, ShippedFlows.Permit);

        Assert.Equal(1, await db.WorkflowVersions.CountAsync());
        Assert.All(await db.WorkflowStages.ToListAsync(), s => Assert.Null(s.NameFa));
    }

    [Fact]
    public void Diff_still_compares_the_persian_name_and_only_the_start_filter_drops_an_added_one()
    {
        var w = Parse(ShippedFlows.Permit);
        foreach (var s in w.Stages) s.BusinessStatus ??= s.Key;
        var stored = w.Stages.Select((s, i) => new PEMS.WorkflowPlatform.Entities.WorkflowStage
        {
            WorkflowStageId = i + 1, Name = s.Name, NameFa = null, StageOrder = s.Order, StageType = s.StageType, ResponsibleRole = s.ResponsibleRole,
            ApprovalStrategy = s.ApprovalStrategy, IsMandatory = s.IsMandatory, Description = s.Description, BusinessStatus = s.BusinessStatus,
        }).ToList();
        var ids = w.Stages.Select((s, i) => (s.Key, Id: i + 1)).ToDictionary(x => x.Key, x => x.Id);
        var transitions = w.Transitions.Select(t => new PEMS.WorkflowPlatform.Entities.WorkflowTransition
        {
            FromStageId = t.From is null ? null : ids[t.From], ToStageId = t.To is null ? null : ids[t.To], ActionType = t.Action, Priority = t.Priority,
        }).ToList();
        var changes = WorkflowShipper.Diff(w, stored, transitions);
        Assert.Equal(w.Stages.Count, changes.Count);
        Assert.All(changes, c => Assert.True(WorkflowShipper.IsPersianNameAdded(c), c));

        stored[0].NameFa = "نام دیگر";   // a Persian name an administrator gave is a change, also at start
        Assert.Single(WorkflowShipper.Diff(w, stored, transitions), c => !WorkflowShipper.IsPersianNameAdded(c));
    }
}
