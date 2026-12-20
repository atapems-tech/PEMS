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
            // staged-import-batch and staged-import-row tables. The two tables of the old import service are dropped. A batch the old service left in
            // status Staged is not carried over: its rows hold names, not the platform keys the new stage resolves (vendor, purchase order, discipline,
            // requisition, transmittal), so they cannot be committed without the lookup the new stage does; the workbook is uploaded again.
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
