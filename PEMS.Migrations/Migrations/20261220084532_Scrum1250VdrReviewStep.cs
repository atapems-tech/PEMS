using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250VdrReviewStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReviewStep",
                table: "VDRItems",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "DocumentIdcReferrals",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Pending",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<DateTime>(
                name: "CreatedDate",
                table: "DocumentIdcReferrals",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "GETDATE()",
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            // the six-step state of the review flow vdr.item: a running review is at its stage, else the stored WorkflowStatus tells (Closed, PendingResubmission), else the item is planned
            migrationBuilder.Sql(@"
UPDATE v SET v.[ReviewStep] = CASE s.[Name] WHEN N'DisciplineReview' THEN N'discipline-review' WHEN N'LeadReview' THEN N'lead-review' WHEN N'ReturnToVendor' THEN N'return-to-vendor' END
FROM [VDRItems] v
INNER JOIN [WorkflowInstances] i ON i.[BusinessObjectType] = N'VDRItem' AND i.[BusinessObjectId] = v.[DocumentId] AND i.[Status] = N'Running'
INNER JOIN [WorkflowStages] s ON s.[WorkflowStageId] = i.[CurrentStageId]
WHERE v.[ReviewStep] IS NULL;

UPDATE [VDRItems] SET [ReviewStep] = CASE [WorkflowStatus] WHEN N'Closed' THEN N'closed' WHEN N'PendingResubmission' THEN N'pending-resubmission' ELSE N'planned' END
WHERE [ReviewStep] IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewStep",
                table: "VDRItems");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "DocumentIdcReferrals",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldDefaultValue: "Pending");

            migrationBuilder.AlterColumn<DateTime>(
                name: "CreatedDate",
                table: "DocumentIdcReferrals",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2",
                oldDefaultValueSql: "GETDATE()");
        }
    }
}
