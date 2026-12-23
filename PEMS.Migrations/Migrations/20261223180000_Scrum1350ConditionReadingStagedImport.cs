using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1350ConditionReadingStagedImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1350 (ERP round 1, e08): the condition reading import is a staged-import profile (import reading-import of the model reliability.condition-reading) that stages into the
            // generic staged-import tables, as the maintenance history import already is (import history-import of the model work.maintenance-history, whose two old tables were left for this
            // migration). The four tables of the two old import services are dropped. As in the MDR migration of wave 2h, a batch left in status Staging is carried as one Discarded batch record
            // (file, counts, a note to upload the workbook again), because the old services kept no copy of the workbook; with no [mod].[staged_import_batch] table yet (made when the application
            // starts, after the migrations) the carry-over is skipped and the migration goes on. The history of Committed batches is not carried (an accepted difference).
            // Every statement is guarded and safe to run again: a table that is not there is neither read nor dropped.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[ConditionReadingImportBatches]', N'U') IS NOT NULL AND OBJECT_ID(N'[dbo].[ConditionReadingImportRows]', N'U') IS NOT NULL AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''reading-import-stage'', N''reliability.condition-reading'', N''legacy-condition-reading-import'', LEFT(b.[FileName], 260), N''Discarded'',
           (SELECT COUNT(*) FROM [dbo].[ConditionReadingImportRows] r WHERE r.[ConditionReadingImportBatchId] = b.[ConditionReadingImportBatchId]),
           (SELECT COUNT(*) FROM [dbo].[ConditionReadingImportRows] r WHERE r.[ConditionReadingImportBatchId] = b.[ConditionReadingImportBatchId] AND r.[Status] = N''New''),
           (SELECT COUNT(*) FROM [dbo].[ConditionReadingImportRows] r WHERE r.[ConditionReadingImportBatchId] = b.[ConditionReadingImportBatchId] AND r.[ValidationStatus] = N''Error''),
           (SELECT COUNT(*) FROM [dbo].[ConditionReadingImportRows] r WHERE r.[ConditionReadingImportBatchId] = b.[ConditionReadingImportBatchId] AND r.[Status] = N''Duplicate''),
           0, 0, 0, 0, 0, 0,
           N''Carried over from the old condition reading import (batch '' + CAST(b.[ConditionReadingImportBatchId] AS nvarchar(20)) + N'') that was still waiting for review. Its rows could not be carried: the workbook was not kept. Upload the workbook again on the Condition Reading Import page.''
    FROM [dbo].[ConditionReadingImportBatches] b
    WHERE b.[Status] = N''Staging'';');
END");

            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[MaintenanceHistoryImportBatches]', N'U') IS NOT NULL AND OBJECT_ID(N'[dbo].[MaintenanceHistoryImportRows]', N'U') IS NOT NULL AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''history-import-stage'', N''work.maintenance-history'', N''legacy-maintenance-history-import'', LEFT(b.[FileName], 260), N''Discarded'',
           (SELECT COUNT(*) FROM [dbo].[MaintenanceHistoryImportRows] r WHERE r.[MaintenanceHistoryImportBatchId] = b.[MaintenanceHistoryImportBatchId]),
           (SELECT COUNT(*) FROM [dbo].[MaintenanceHistoryImportRows] r WHERE r.[MaintenanceHistoryImportBatchId] = b.[MaintenanceHistoryImportBatchId] AND r.[Status] = N''New''),
           (SELECT COUNT(*) FROM [dbo].[MaintenanceHistoryImportRows] r WHERE r.[MaintenanceHistoryImportBatchId] = b.[MaintenanceHistoryImportBatchId] AND r.[ValidationStatus] = N''Error''),
           (SELECT COUNT(*) FROM [dbo].[MaintenanceHistoryImportRows] r WHERE r.[MaintenanceHistoryImportBatchId] = b.[MaintenanceHistoryImportBatchId] AND r.[Status] = N''Duplicate''),
           0, 0, 0, 0, 0, 0,
           N''Carried over from the old maintenance history import (batch '' + CAST(b.[MaintenanceHistoryImportBatchId] AS nvarchar(20)) + N'') that was still waiting for review. Its rows could not be carried: the workbook was not kept. Upload the workbook again on the Maintenance History Import page.''
    FROM [dbo].[MaintenanceHistoryImportBatches] b
    WHERE b.[Status] = N''Staging'';');
END");

            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[ConditionReadingImportRows]', N'U') IS NOT NULL DROP TABLE [dbo].[ConditionReadingImportRows];
IF OBJECT_ID(N'[dbo].[ConditionReadingImportBatches]', N'U') IS NOT NULL DROP TABLE [dbo].[ConditionReadingImportBatches];
IF OBJECT_ID(N'[dbo].[MaintenanceHistoryImportRows]', N'U') IS NOT NULL DROP TABLE [dbo].[MaintenanceHistoryImportRows];
IF OBJECT_ID(N'[dbo].[MaintenanceHistoryImportBatches]', N'U') IS NOT NULL DROP TABLE [dbo].[MaintenanceHistoryImportBatches];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MaintenanceHistoryImportBatches",
                columns: table => new
                {
                    MaintenanceHistoryImportBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ImportedById = table.Column<int>(type: "int", nullable: true),
                    ImportDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceHistoryImportBatches", x => x.MaintenanceHistoryImportBatchId);
                    table.ForeignKey(
                        name: "FK_MaintenanceHistoryImportBatches_Employees_ImportedById",
                        column: x => x.ImportedById,
                        principalTable: "Employees",
                        principalColumn: "EmployeeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaintenanceHistoryImportRows",
                columns: table => new
                {
                    MaintenanceHistoryImportRowId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MaintenanceHistoryImportBatchId = table.Column<int>(type: "int", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    SourceRowNumber = table.Column<int>(type: "int", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IncludeInCommit = table.Column<bool>(type: "bit", nullable: false),
                    ValidationStatus = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidationMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResolvedEquipmentId = table.Column<int>(type: "int", nullable: true),
                    ResolvedWorkOrderId = table.Column<int>(type: "int", nullable: true),
                    DuplicateOfMaintenanceHistoryId = table.Column<int>(type: "int", nullable: true),
                    CommittedMaintenanceHistoryId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceHistoryImportRows", x => x.MaintenanceHistoryImportRowId);
                    table.ForeignKey(
                        name: "FK_MaintenanceHistoryImportRows_MaintenanceHistoryImportBatches_MaintenanceHistoryImportBatchId",
                        column: x => x.MaintenanceHistoryImportBatchId,
                        principalTable: "MaintenanceHistoryImportBatches",
                        principalColumn: "MaintenanceHistoryImportBatchId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceHistoryImportBatches_ImportedById",
                table: "MaintenanceHistoryImportBatches",
                column: "ImportedById");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceHistoryImportRows_MaintenanceHistoryImportBatchId",
                table: "MaintenanceHistoryImportRows",
                column: "MaintenanceHistoryImportBatchId");

            migrationBuilder.CreateTable(
                name: "ConditionReadingImportBatches",
                columns: table => new
                {
                    ConditionReadingImportBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ImportedById = table.Column<int>(type: "int", nullable: true),
                    ImportDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConditionReadingImportBatches", x => x.ConditionReadingImportBatchId);
                    table.ForeignKey(
                        name: "FK_ConditionReadingImportBatches_Employees_ImportedById",
                        column: x => x.ImportedById,
                        principalTable: "Employees",
                        principalColumn: "EmployeeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ConditionReadingImportRows",
                columns: table => new
                {
                    ConditionReadingImportRowId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConditionReadingImportBatchId = table.Column<int>(type: "int", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    SourceRowNumber = table.Column<int>(type: "int", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IncludeInCommit = table.Column<bool>(type: "bit", nullable: false),
                    ValidationStatus = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidationMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResolvedConditionMonitoringPointId = table.Column<int>(type: "int", nullable: true),
                    DuplicateOfConditionReadingId = table.Column<int>(type: "int", nullable: true),
                    CommittedConditionReadingId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConditionReadingImportRows", x => x.ConditionReadingImportRowId);
                    table.ForeignKey(
                        name: "FK_ConditionReadingImportRows_ConditionReadingImportBatches_ConditionReadingImportBatchId",
                        column: x => x.ConditionReadingImportBatchId,
                        principalTable: "ConditionReadingImportBatches",
                        principalColumn: "ConditionReadingImportBatchId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConditionReadingImportBatches_ImportedById",
                table: "ConditionReadingImportBatches",
                column: "ImportedById");

            migrationBuilder.CreateIndex(
                name: "IX_ConditionReadingImportRows_ConditionReadingImportBatchId",
                table: "ConditionReadingImportRows",
                column: "ConditionReadingImportBatchId");
        }
    }
}
