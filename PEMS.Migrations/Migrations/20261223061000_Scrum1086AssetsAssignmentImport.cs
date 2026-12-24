using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1086AssetsAssignmentImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1086: the workbook that assigns equipment to functional locations is the import section efla of the model assets.equipment, staged in the generic staged-import tables.
            // As in the two imports before it, a batch still waiting for review is carried as one Discarded batch record with a note to upload the workbook again, and the two old staging
            // tables are dropped. Committed batches are not carried (their locations are on the equipment). Every statement is guarded, so it runs again and on a database without the tables.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentBatches]', N'U') IS NOT NULL AND OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentRows]', N'U') IS NOT NULL AND OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
    INSERT INTO [mod].[staged_import_batch]
        ([IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status],
         [totalRows], [validRows], [invalidRows], [duplicateRows], [committedRows], [createdRows], [updatedRows], [skippedRows], [conflictRows], [unresolvedRows], [notes])
    SELECT 1, b.[ImportDate], N''migration'', N''efla-stage'', N''assets.equipment'', N''legacy-equipment-functional-location'', LEFT(b.[FileName], 260), N''Discarded'',
           COUNT(r.[RowNumber]),
           SUM(CASE WHEN r.[Status] = N''Exact'' THEN 1 ELSE 0 END),
           SUM(CASE WHEN r.[Status] = N''ValidationError'' THEN 1 ELSE 0 END),
           SUM(CASE WHEN r.[Status] = N''NoChange'' THEN 1 ELSE 0 END),
           0, 0, 0, 0,
           SUM(CASE WHEN r.[Status] = N''AlreadyAssigned'' THEN 1 ELSE 0 END),
           SUM(CASE WHEN r.[Status] LIKE N''Unresolved%'' OR r.[Status] LIKE N''Conflict%'' THEN 1 ELSE 0 END),
           N''Carried over from the old assignment import (batch '' + CAST(b.[EquipmentFunctionalLocationAssignmentBatchId] AS nvarchar(20)) + N'') that was still waiting for review. Upload the workbook again.''
    FROM [dbo].[EquipmentFunctionalLocationAssignmentBatches] b
    LEFT JOIN [dbo].[EquipmentFunctionalLocationAssignmentRows] r ON r.[EquipmentFunctionalLocationAssignmentBatchId] = b.[EquipmentFunctionalLocationAssignmentBatchId]
    WHERE b.[Status] = N''Staging''
    GROUP BY b.[EquipmentFunctionalLocationAssignmentBatchId], b.[ImportDate], b.[FileName];');
END");

            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentRows]', N'U') IS NOT NULL DROP TABLE [dbo].[EquipmentFunctionalLocationAssignmentRows];
IF OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentBatches]', N'U') IS NOT NULL DROP TABLE [dbo].[EquipmentFunctionalLocationAssignmentBatches];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // the two tables come back empty; the carried batch records stay (they are history)
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentBatches]', N'U') IS NULL
CREATE TABLE [dbo].[EquipmentFunctionalLocationAssignmentBatches] (
    [EquipmentFunctionalLocationAssignmentBatchId] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EquipmentFunctionalLocationAssignmentBatches] PRIMARY KEY,
    [FileName] nvarchar(max) NOT NULL, [ImportedById] int NULL, [ImportDate] datetime2 NOT NULL, [Status] nvarchar(max) NOT NULL,
    CONSTRAINT [FK_EquipmentFunctionalLocationAssignmentBatches_Employees_ImportedById] FOREIGN KEY ([ImportedById]) REFERENCES [dbo].[Employees] ([EmployeeId]));
IF OBJECT_ID(N'[dbo].[EquipmentFunctionalLocationAssignmentRows]', N'U') IS NULL
CREATE TABLE [dbo].[EquipmentFunctionalLocationAssignmentRows] (
    [EquipmentFunctionalLocationAssignmentRowId] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EquipmentFunctionalLocationAssignmentRows] PRIMARY KEY,
    [EquipmentFunctionalLocationAssignmentBatchId] int NOT NULL, [RowNumber] int NOT NULL, [SourceRowNumber] int NOT NULL, [PayloadJson] nvarchar(max) NOT NULL,
    [IncludeInCommit] bit NOT NULL, [ValidationStatus] nvarchar(max) NOT NULL, [ValidationMessage] nvarchar(max) NULL, [Status] nvarchar(max) NOT NULL,
    [ResolvedEquipmentId] int NULL, [ResolvedFunctionalLocationId] int NULL, [PreviousFunctionalLocationId] int NULL, [ReplaceExistingAssignment] bit NOT NULL, [CommittedAssignment] bit NOT NULL,
    CONSTRAINT [FK_EquipmentFunctionalLocationAssignmentRows_EquipmentFunctionalLocationAssignmentBatches] FOREIGN KEY ([EquipmentFunctionalLocationAssignmentBatchId])
        REFERENCES [dbo].[EquipmentFunctionalLocationAssignmentBatches] ([EquipmentFunctionalLocationAssignmentBatchId]) ON DELETE CASCADE);");
        }
    }
}
