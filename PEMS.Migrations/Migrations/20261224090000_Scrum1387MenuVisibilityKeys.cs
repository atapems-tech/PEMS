using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1387: what an administrator set per role on the navigation visibility page (Show, Hide) was kept by names of its own; it is kept by the keys of the menu entries now. The rows the role
    /// catalog wrote by itself (a role sees the module it needs) leave: a role sees the pages it has the right to.
    /// Two badges that were names in the code are data sources now.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261224090000_Scrum1387MenuVisibilityKeys")]
    public partial class Scrum1387MenuVisibilityKeys : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[NavigationVisibilityOverrides]', N'U') IS NOT NULL
BEGIN
    DELETE FROM [dbo].[NavigationVisibilityOverrides] WHERE [Reason] LIKE N'Role Catalog default:%' AND [ModifiedDate] IS NULL AND [IsVisible] = 1;
    DECLARE @keys TABLE ([ModuleKey] nvarchar(100), [ItemKey] nvarchar(150) NULL, [Key] nvarchar(100));
    INSERT INTO @keys VALUES
        (N'EngineeringManagement', NULL, N'sec.eng'), (N'AIIntelligence', NULL, N'sec.ai'), (N'CorrespondenceDocControl', NULL, N'sec.correspondence'),
        (N'QualityControl', NULL, N'sec.quality'), (N'ProjectControls', NULL, N'sec.projctrl'), (N'CmmsIntegration', NULL, N'sec.cmms'),
        (N'Operations', NULL, N'sec.operations'), (N'Administration', NULL, N'sec.admin'), (N'QuickSetup', NULL, N'quicksetup'),
        (N'ImportCenter', NULL, N'importcenter'), (N'Administration', NULL, N'definition-studio'), (N'ContractManagement', NULL, N'proc.vendors'),
        (N'EngineeringManagement', NULL, N'proc.mr'), (N'EngineeringManagement', NULL, N'proc.package'), (N'EngineeringManagement', NULL, N'proc.tender'),
        (N'ContractManagement', NULL, N'proc.po'), (N'ContractManagement', NULL, N'proc.contracts'), (N'ContractManagement', NULL, N'proc.milestones'),
        (N'ContractManagement', NULL, N'proc.claims'), (N'Inventory', NULL, N'proc.wh.dashboard'), (N'Inventory', NULL, N'proc.wh.material'),
        (N'Inventory', NULL, N'proc.wh.irn'), (N'Inventory', NULL, N'proc.wh.ledger'), (N'Inventory', NULL, N'proc.wh.sr'),
        (N'Inventory', NULL, N'proc.wh.replenishment'), (N'Inventory', NULL, N'proc.wh.masterdata'), (N'CmmsIntegration', N'Equipment', N'cmms.equipment'),
        (N'CmmsIntegration', N'Instrument', N'cmms.instrument'), (N'CmmsIntegration', N'Asset', N'cmms.asset'), (N'CmmsIntegration', N'MaintenanceStrategy', N'cmms.strategy'),
        (N'CmmsIntegration', N'MaintenancePlan', N'cmms.plan'), (N'CmmsIntegration', N'CmmsOperations', N'cmms.backlog'), (N'CmmsIntegration', N'MaintenanceCalendar', N'cmms.calendar'),
        (N'CmmsIntegration', N'JobPlan', N'cmms.jobplan'), (N'CmmsIntegration', N'WorkRequest', N'cmms.workrequest'), (N'CmmsIntegration', N'WorkOrder', N'cmms.workorder'),
        (N'CmmsIntegration', N'SparePart', N'cmms.sparepart'), (N'CmmsIntegration', N'Team', N'cmms.team'), (N'CmmsIntegration', N'Crew', N'cmms.crew'),
        (N'CmmsIntegration', N'ShiftHandover', N'cmms.shifthandover'), (N'CmmsIntegration', N'MaintenanceMasterData', N'cmms.masterdata'), (N'CmmsIntegration', N'EquipmentClassification', N'cmms.classification'),
        (N'CmmsIntegration', N'CmmsReadiness', N'cmms.readiness'), (N'CmmsIntegration', N'CmmsOperations', N'cmms.operations'), (N'CmmsIntegration', N'RcmFmea', N'cmms.rcm'),
        (N'CmmsIntegration', N'EquipmentCriticality', N'cmms.criticality'), (N'CmmsIntegration', N'CriticalityAssessment', N'cmms.assessment'), (N'CmmsIntegration', N'Reliability', N'cmms.reliability'),
        (N'CmmsIntegration', N'Inspection', N'cmms.inspection'), (N'CmmsIntegration', N'Kpi', N'cmms.kpi'), (N'CmmsIntegration', N'Permit', N'cmms.permit'),
        (N'CmmsIntegration', N'FunctionalLocation', N'cmms.fl'), (N'CmmsIntegration', N'Barcode', N'cmms.barcode');
    INSERT INTO [dbo].[NavigationVisibilityOverrides] ([RoleId], [ModuleKey], [ItemKey], [IsVisible], [Reason], [CreatedBy], [CreatedDate], [ModifiedBy], [ModifiedDate])
    SELECT o.[RoleId], k.[Key], NULL, o.[IsVisible], o.[Reason], o.[CreatedBy], o.[CreatedDate], o.[ModifiedBy], o.[ModifiedDate]
    FROM [dbo].[NavigationVisibilityOverrides] o
    JOIN @keys k ON k.[ModuleKey] = o.[ModuleKey] AND ISNULL(k.[ItemKey], N'') = ISNULL(o.[ItemKey], N'')
    WHERE NOT EXISTS (SELECT 1 FROM [dbo].[NavigationVisibilityOverrides] n WHERE n.[RoleId] = o.[RoleId] AND n.[ModuleKey] = k.[Key] AND n.[ItemKey] IS NULL);
    DELETE o FROM [dbo].[NavigationVisibilityOverrides] o
    WHERE EXISTS (SELECT 1 FROM @keys k WHERE k.[ModuleKey] = o.[ModuleKey] AND ISNULL(k.[ItemKey], N'') = ISNULL(o.[ItemKey], N''));
END
IF OBJECT_ID(N'[dbo].[NavigationMenuItems]', N'U') IS NOT NULL
    UPDATE [dbo].[NavigationMenuItems] SET [BadgeKey] = CASE [BadgeKey] WHEN N'workorders.open' THEN N'source:work-order-open-count' ELSE N'source:store-requisition-awaiting-count:danger' END
    WHERE [BadgeKey] IN (N'workorders.open', N'storerequisitions.awaitingapproval');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // the keys of the entries say more than the old names; there is no way back
        }
    }
}
