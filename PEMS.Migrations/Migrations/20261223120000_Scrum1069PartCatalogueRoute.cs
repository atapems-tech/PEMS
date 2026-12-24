using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1069PartCatalogueRoute : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1069: the approval of a part catalogue request is the flow part-catalogue.request; RouteStatus holds its status. Status and CurrentStepKey stay and are written by the flow.
            // A request in approval stands on the status of its current step; the running instance is carried over by the flow's legacy block when the application starts.
            // A request of the first version (in approval without a workflow instance) has no one the flow could take over: it waits for its route, and the requester or an administrator starts it again.
            migrationBuilder.Sql(@"IF COL_LENGTH(N'[dbo].[PartCatalogueRequests]', N'RouteStatus') IS NULL ALTER TABLE [dbo].[PartCatalogueRequests] ADD [RouteStatus] nvarchar(40) NULL;");
            migrationBuilder.Sql(@"EXEC(N'
UPDATE [dbo].[PartCatalogueRequests] SET [Status] = N''OrgResolution'', [CurrentStepKey] = NULL, [RoutingBlockReason] = N''LegacyRoute''
WHERE [RouteStatus] IS NULL AND [Status] = N''InApproval'' AND ([WorkflowInstanceId] IS NULL OR [CurrentStepKey] IS NULL OR [CurrentStepKey] NOT IN (N''DirectManager'', N''SuperiorManager'', N''MaintenanceSupervisor'', N''SparePartsSpecialist'', N''SourcingUnit'', N''CommodityGroupReview'', N''PartCataloguer'', N''InventoryControl''));
UPDATE [dbo].[PartCatalogueRequests] SET [RouteStatus] = CASE [Status]
    WHEN N''Draft'' THEN N''draft'' WHEN N''Returned'' THEN N''returned'' WHEN N''OrgResolution'' THEN N''blocked'' WHEN N''Completed'' THEN N''completed'' WHEN N''Cancelled'' THEN N''cancelled''
    WHEN N''InApproval'' THEN CASE [CurrentStepKey] WHEN N''DirectManager'' THEN N''direct-manager'' WHEN N''SuperiorManager'' THEN N''superior-manager'' WHEN N''MaintenanceSupervisor'' THEN N''maintenance-supervisor'' WHEN N''SparePartsSpecialist'' THEN N''spare-parts-specialist'' WHEN N''SourcingUnit'' THEN N''sourcing-unit'' WHEN N''CommodityGroupReview'' THEN N''commodity-group-review'' WHEN N''PartCataloguer'' THEN N''part-cataloguer'' WHEN N''InventoryControl'' THEN N''inventory-control'' END END
WHERE [RouteStatus] IS NULL;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RouteStatus",
                table: "PartCatalogueRequests");
        }
    }
}
