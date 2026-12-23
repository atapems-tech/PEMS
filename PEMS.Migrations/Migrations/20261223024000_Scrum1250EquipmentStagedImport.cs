using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250EquipmentStagedImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (ERP round 1): the equipment workbook import is the import section of the model assets.equipment (profile equipment-import-stage) and stages into the generic
            // staged-import tables. The two tables of the old import service are dropped. As in the MDR migration of wave 2h, a batch still in status Staging is carried as one Discarded
            // batch record (file, project, row count, a note to upload the workbook again): its rows hold the old payload, not the fields of the model. With no [mod].[staged_import_batch]
            // table yet (it is made when the application starts, after the migrations) the carry-over is skipped and the migration goes on. Committed batches are not carried (their
            // equipment is in the register). Every statement is guarded, so the migration can run again and on a database that never had the tables.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EquipmentImportBatches]', N'U') IS NOT NULL AND OBJECT_ID(N'[dbo].[EquipmentImportRows]', N'U') IS NOT NULL AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''equipment-import-stage'', N''assets.equipment'', N''legacy-equipment-import'', LEFT(b.[FileName], 260), N''Discarded'',
           (SELECT COUNT(*) FROM [dbo].[EquipmentImportRows] r WHERE r.[EquipmentImportBatchId] = b.[EquipmentImportBatchId]),
           (SELECT COUNT(*) FROM [dbo].[EquipmentImportRows] r WHERE r.[EquipmentImportBatchId] = b.[EquipmentImportBatchId] AND r.[ValidationStatus] = N''Valid''),
           0,
           (SELECT COUNT(*) FROM [dbo].[EquipmentImportRows] r WHERE r.[EquipmentImportBatchId] = b.[EquipmentImportBatchId] AND r.[ValidationStatus] <> N''Valid''),
           0, 0, 0, 0, 0, 0,
           N''Carried over from the old equipment import (batch '' + CAST(b.[EquipmentImportBatchId] AS nvarchar(20)) + N'', project '' + ISNULL(p.[ProjectName], CAST(b.[ProjectId] AS nvarchar(20))) + N'') that was still waiting for review. Upload the workbook again.''
    FROM [dbo].[EquipmentImportBatches] b
    LEFT JOIN [dbo].[Projects] p ON p.[ProjectId] = b.[ProjectId]
    WHERE b.[Status] = N''Staging'';');
END");

            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EquipmentImportRows]', N'U') IS NOT NULL DROP TABLE [dbo].[EquipmentImportRows];
IF OBJECT_ID(N'[dbo].[EquipmentImportBatches]', N'U') IS NOT NULL DROP TABLE [dbo].[EquipmentImportBatches];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EquipmentImportBatches",
                columns: table => new
                {
                    EquipmentImportBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ImportDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ImportedById = table.Column<int>(type: "int", nullable: true),
                    ProjectId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquipmentImportBatches", x => x.EquipmentImportBatchId);
                    table.ForeignKey(
                        name: "FK_EquipmentImportBatches_Employees_ImportedById",
                        column: x => x.ImportedById,
                        principalTable: "Employees",
                        principalColumn: "EmployeeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EquipmentImportBatches_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "ProjectId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EquipmentImportRows",
                columns: table => new
                {
                    EquipmentImportRowId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedEquipmentId = table.Column<int>(type: "int", nullable: true),
                    EquipmentImportBatchId = table.Column<int>(type: "int", nullable: false),
                    IncludeInCommit = table.Column<bool>(type: "bit", nullable: false),
                    IsUpdate = table.Column<bool>(type: "bit", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    ValidationMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ValidationStatus = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquipmentImportRows", x => x.EquipmentImportRowId);
                    table.ForeignKey(
                        name: "FK_EquipmentImportRows_EquipmentImportBatches_EquipmentImportBatchId",
                        column: x => x.EquipmentImportBatchId,
                        principalTable: "EquipmentImportBatches",
                        principalColumn: "EquipmentImportBatchId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentImportBatches_ImportedById",
                table: "EquipmentImportBatches",
                column: "ImportedById");

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentImportBatches_ProjectId",
                table: "EquipmentImportBatches",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentImportRows_EquipmentImportBatchId",
                table: "EquipmentImportRows",
                column: "EquipmentImportBatchId");
        }
    }
}
