using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250MdrStagedImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2h): the MDR import is a staged-import profile (action mdr-import-stage of the model documents.item) that stages into the generic staged-import tables.
            // The two tables of the old import service are dropped. As in the VDR migration of wave 2f, a batch left in status Staged is carried as one Discarded batch record (file,
            // project, counts, a note to upload the workbook again), because its rows hold names and the old service kept no copy of the workbook; with no
            // [mod].[staged_import_batch] table yet (made when the application starts, after the migrations) the carry-over is skipped and the migration goes on (a stopped migration keeps the application down):
            // the Staged batches are dropped with their tables and their workbooks uploaded again. The history of Committed and Discarded batches is not carried (an accepted difference).
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM [dbo].[MDRImportBatches] WHERE [Status] = N'Staged') AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''mdr-import-stage'', N''documents.item'', N''legacy-mdr-import'', LEFT(b.[FileName], 260), N''Discarded'',
           b.[RowsTotal], b.[RowsValid] + b.[RowsWarning], b.[RowsError], b.[RowsDuplicate], 0, 0, 0, 0, 0, 0,
           N''Carried over from the old MDR import (batch '' + CAST(b.[MDRImportBatchId] AS nvarchar(20)) + N'', project '' + ISNULL(p.[ProjectName], CAST(b.[ProjectId] AS nvarchar(20))) + N'') that was still waiting for review. Its rows could not be carried: they hold names, not the keys the new import resolves, and the workbook was not kept. Upload the workbook again with Stage an MDR register workbook.''
    FROM [dbo].[MDRImportBatches] b
    LEFT JOIN [dbo].[Projects] p ON p.[ProjectId] = b.[ProjectId]
    WHERE b.[Status] = N''Staged'';');
END");

            migrationBuilder.DropTable(
                name: "MDRImportRows");

            migrationBuilder.DropTable(
                name: "MDRImportBatches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MDRImportBatches",
                columns: table => new
                {
                    MDRImportBatchId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProjectId = table.Column<int>(type: "int", nullable: false),
                    CommittedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    HeaderWarningsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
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
                    table.PrimaryKey("PK_MDRImportBatches", x => x.MDRImportBatchId);
                    table.ForeignKey(
                        name: "FK_MDRImportBatches_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "ProjectId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MDRImportRows",
                columns: table => new
                {
                    MDRImportRowId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MDRImportBatchId = table.Column<int>(type: "int", nullable: false),
                    CreatedDocumentId = table.Column<int>(type: "int", nullable: true),
                    DocumentNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IncludeInCommit = table.Column<bool>(type: "bit", nullable: false),
                    IsDuplicate = table.Column<bool>(type: "bit", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    SheetName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ValidationMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ValidationStatus = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MDRImportRows", x => x.MDRImportRowId);
                    table.ForeignKey(
                        name: "FK_MDRImportRows_MDRImportBatches_MDRImportBatchId",
                        column: x => x.MDRImportBatchId,
                        principalTable: "MDRImportBatches",
                        principalColumn: "MDRImportBatchId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MDRImportBatches_ProjectId",
                table: "MDRImportBatches",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_MDRImportRows_MDRImportBatchId",
                table: "MDRImportRows",
                column: "MDRImportBatchId");
        }
    }
}
