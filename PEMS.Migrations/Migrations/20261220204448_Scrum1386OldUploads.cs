using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1386: before the next migrations drop the tables of the seven old import services, their finished uploads are kept as batches of the staged import: the file, who uploaded it and when,
    /// and how many rows it had. (A discarded upload was deleted by the old pages.) The batch table is made here when an old upload needs it (the start makes it only after the migrations), so the next migrations also keep the
    /// uploads that wait for review. A database without an old upload, or one that already dropped the tables, is left as it is.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261220204448_Scrum1386OldUploads")]
    public partial class Scrum1386OldUploads : Migration
    {
        /// <summary>The batch table as the record engine makes it; the start adds what a later version needs.</summary>
        public const string BatchTable = @"CREATE TABLE [mod].[staged_import_batch] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_staged_import_batch] PRIMARY KEY, [RecordKey] nvarchar(100) NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_staged_import_batch_IsActive] DEFAULT (1), [CreatedAtUtc] datetime2 NOT NULL CONSTRAINT [DF_staged_import_batch_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
    [CreatedBy] nvarchar(256) NULL, [UpdatedAtUtc] datetime2 NULL, [UpdatedBy] nvarchar(256) NULL, [RowVersion] rowversion NOT NULL,
    [profileKey] nvarchar(100) NULL, [targetRecordType] nvarchar(100) NULL, [mappingVersion] nvarchar(80) NULL, [fileName] nvarchar(260) NULL, [status] nvarchar(30) NULL,
    [totalRows] int NULL, [validRows] int NULL, [invalidRows] int NULL, [duplicateRows] int NULL, [committedRows] int NULL, [createdRows] int NULL, [updatedRows] int NULL, [skippedRows] int NULL,
    [conflictRows] int NULL, [unresolvedRows] int NULL, [committedBy] nvarchar(256) NULL, [committedAt] datetime2 NULL, [notes] nvarchar(max) NULL);";

        /// <summary>The old tables (name + Batches, name + Rows, key name + BatchId), the import that replaced them and the model it fills.</summary>
        private static readonly (string Old, string Profile, string Model)[] Imports =
        [
            ("VDRImport", "vdr-import-stage", "vdr.item"), ("MDRImport", "mdr-import-stage", "documents.item"), ("EquipmentImport", "equipment-import-stage", "assets.equipment"),
            ("FunctionalLocationImport", "fl-import-stage", "assets.functional-location"), ("EquipmentFunctionalLocationAssignment", "efla-stage", "assets.equipment"),
            ("ConditionReadingImport", "reading-import-stage", "reliability.condition-reading"), ("MaintenanceHistoryImport", "history-import-stage", "work.maintenance-history"),
        ];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (old, profile, model) in Imports) migrationBuilder.Sql(Keep(old, profile, model));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // the kept uploads are history: they stay
        }

        /// <summary>The statement of one old import; safe to run again (a kept upload is found by its record key).</summary>
        public static string Keep(string old, string profile, string model) => $@"
IF OBJECT_ID(N'[dbo].[{old}Batches]', N'U') IS NOT NULL AND OBJECT_ID(N'[dbo].[{old}Rows]', N'U') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NULL AND EXISTS (SELECT 1 FROM sys.partitions WHERE [object_id] = OBJECT_ID(N'[dbo].[{old}Batches]') AND [index_id] IN (0, 1) AND [rows] > 0)
    BEGIN
        IF SCHEMA_ID(N'mod') IS NULL EXEC(N'CREATE SCHEMA [mod]');
        EXEC(N'{BatchTable}');
    END;
    IF OBJECT_ID(N'[mod].[staged_import_batch]', N'U') IS NOT NULL
        EXEC(N'
        INSERT INTO [mod].[staged_import_batch] ([RecordKey], [IsActive], [CreatedAtUtc], [CreatedBy], [profileKey], [targetRecordType], [mappingVersion], [fileName], [status], [totalRows], [committedRows], [notes])
        SELECT k.[RecordKey], 1, b.[ImportDate], u.[UserName], N''{profile}'', N''{model}'', N''old-import'', LEFT(b.[FileName], 260), b.[Status], n.[Total],
               n.[Chosen], N''Kept from the import page before the update; its rows are no longer stored.''
        FROM [dbo].[{old}Batches] b
        CROSS APPLY (SELECT N''old:{old}:'' + CAST(b.[{old}BatchId] AS nvarchar(20)) AS [RecordKey]) k
        CROSS APPLY (SELECT COUNT(*) AS [Total], COALESCE(SUM(CASE WHEN r.[IncludeInCommit] = 1 THEN 1 ELSE 0 END), 0) AS [Chosen] FROM [dbo].[{old}Rows] r WHERE r.[{old}BatchId] = b.[{old}BatchId]) n
        OUTER APPLY (SELECT TOP (1) [UserName] FROM [dbo].[AspNetUsers] WHERE [EmployeeId] = b.[ImportedById] ORDER BY [Id]) u
        WHERE b.[Status] = N''Committed'' AND NOT EXISTS (SELECT 1 FROM [mod].[staged_import_batch] s WHERE s.[RecordKey] = k.[RecordKey]);');
END";
    }
}
