using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1497: a version of a definition stands in one table and names its change set there. The set a version had is read from the copy in
    /// [admin].[definition-version]; that table is written no more and keeps its rows.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261228170000_Scrum1497VersionNamesItsChangeSet")]
    public partial class Scrum1497VersionNamesItsChangeSet : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF COL_LENGTH(N'[dbo].[DefinitionVersions]', N'ChangeSetId') IS NULL ALTER TABLE [dbo].[DefinitionVersions] ADD [ChangeSetId] int NULL;");
            // in EXEC: the column and the copy are not there yet when the batch is read
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[admin].[definition-version]', N'U') IS NOT NULL EXEC(N'
UPDATE v SET [ChangeSetId] = c.[change-set]
FROM [dbo].[DefinitionVersions] v
INNER JOIN [dbo].[Definitions] d ON d.[DefinitionId] = v.[DefinitionId] AND d.[AppKey] = N''core''
INNER JOIN [admin].[definition-version] c ON c.[kind] = d.[Kind] AND c.[version] = v.[VersionNumber]
  AND d.[Key] = CASE WHEN c.[kind] = N''module'' THEN c.[module] WHEN c.[kind] IN (N''flow'', N''workflow'') THEN CONCAT(c.[module], N''.'', c.[model])
    ELSE CONCAT(c.[module], N''.'' + c.[model], N''.'', c.[slug]) END
WHERE v.[ChangeSetId] IS NULL AND c.[change-set] IS NOT NULL;');
IF INDEXPROPERTY(OBJECT_ID(N'[dbo].[DefinitionVersions]'), N'IX_DefinitionVersions_ChangeSet', 'IndexID') IS NULL
  EXEC(N'CREATE INDEX [IX_DefinitionVersions_ChangeSet] ON [dbo].[DefinitionVersions] ([ChangeSetId]);');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP INDEX [IX_DefinitionVersions_ChangeSet] ON [dbo].[DefinitionVersions];
ALTER TABLE [dbo].[DefinitionVersions] DROP COLUMN [ChangeSetId];");
        }
    }
}
