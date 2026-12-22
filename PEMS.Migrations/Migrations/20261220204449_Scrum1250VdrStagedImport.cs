using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250VdrStagedImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2, E1): the VDR import is a staged-import profile (action vdr-import-stage of the model vdr.item) that stages into the generic
            // staged-import-batch and staged-import-row tables. The two tables of the old import service are dropped.
            // A batch the old service left in status Staged cannot be carried row by row: its rows hold names, not the platform keys the new stage resolves
            // (vendor, purchase order, discipline, requisition, transmittal), the values the stage derives from the revision blocks (status, dates) are not in them,
            // and the old service kept no copy of the workbook, so the new stage cannot be run again over it. It is carried over as a batch record instead: one
            // staged-import-batch row per old Staged batch with the status Discarded, its file name, project and counts, and a note that says to upload the workbook again.
            // Nothing is lost silently: the batch list of the VDR import shows each one. The staged-import-batch table is made when the application starts, after the
            // migrations: on a database that has none yet the carry-over is skipped (the migration never stops, a stopped migration keeps the application down) and the old Staged batches are dropped with
            // their tables; their workbooks were never kept, so they are uploaded again either way. The history of Committed and Discarded batches is not carried (an accepted difference).
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM [dbo].[VDRImportBatches] WHERE [Status] = N'Staged') AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''vdr-import-stage'', N''vdr.item'', N''legacy-vdr-import'', LEFT(b.[FileName], 260), N''Discarded'',
           b.[RowsTotal], b.[RowsValid] + b.[RowsWarning], b.[RowsError], b.[RowsDuplicate], 0, 0, 0, 0, 0, 0,
           N''Carried over from the old VDR import (batch '' + CAST(b.[VDRImportBatchId] AS nvarchar(20)) + N'', project '' + ISNULL(p.[ProjectName], CAST(b.[ProjectId] AS nvarchar(20))) + N'') that was still waiting for review. Its rows could not be carried: they hold names, not the keys the new import resolves, and the workbook was not kept. Upload the workbook again with Stage a VDR register workbook.''
    FROM [dbo].[VDRImportBatches] b
    LEFT JOIN [dbo].[Projects] p ON p.[ProjectId] = b.[ProjectId]
    WHERE b.[Status] = N''Staged'';');
END");

            migrationBuilder.DropTable(
                name: "VDRImportRows");

            migrationBuilder.DropTable(
                name: "VDRImportBatches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VDRImportBatches",
                columns: table => new
                {
                    VDRImportBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProjectId = table.Column<int>(type: "int", nullable: false),
                    CommittedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ImportDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ImportedById = table.Column<int>(type: "int", nullable: true),
                    RowsDuplicate = table.Column<int>(type: "int", nullable: false),
                    RowsError = table.Column<int>(type: "int", nullable: false),
                    RowsTotal = table.Column<int>(type: "int", nullable: false),
                    RowsValid = table.Column<int>(type: "int", nullable: false),
                    RowsWarning = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VDRImportBatches", x => x.VDRImportBatchId);
                    table.ForeignKey(
                        name: "FK_VDRImportBatches_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "ProjectId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VDRImportRows",
                columns: table => new
                {
                    VDRImportRowId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VDRImportBatchId = table.Column<int>(type: "int", nullable: false),
                    CreatedVDRItemId = table.Column<int>(type: "int", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IncludeInCommit = table.Column<bool>(type: "bit", nullable: false),
                    IsDuplicate = table.Column<bool>(type: "bit", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    ValidationMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ValidationStatus = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    VendorNameRaw = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VDRImportRows", x => x.VDRImportRowId);
                    table.ForeignKey(
                        name: "FK_VDRImportRows_VDRImportBatches_VDRImportBatchId",
                        column: x => x.VDRImportBatchId,
                        principalTable: "VDRImportBatches",
                        principalColumn: "VDRImportBatchId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VDRImportBatches_ProjectId",
                table: "VDRImportBatches",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_VDRImportRows_VDRImportBatchId",
                table: "VDRImportRows",
                column: "VDRImportBatchId");
        }
    }
}
