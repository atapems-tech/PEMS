using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1223, SCRUM-1273: a version of a definition keeps the title and description it brings, and whether its content is the product's. Nothing is filled: a version of before has no title of
    /// its own, and the shipped version of a definition is already named by Definitions.ShippedVersionId.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261225090000_Scrum1223VersionTitleAndOrigin")]
    public partial class Scrum1223VersionTitleAndOrigin : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF COL_LENGTH(N'[dbo].[DefinitionVersions]', N'TitleJson') IS NULL ALTER TABLE [dbo].[DefinitionVersions] ADD [TitleJson] nvarchar(max) NULL;
IF COL_LENGTH(N'[dbo].[DefinitionVersions]', N'DescriptionJson') IS NULL ALTER TABLE [dbo].[DefinitionVersions] ADD [DescriptionJson] nvarchar(max) NULL;
IF COL_LENGTH(N'[dbo].[DefinitionVersions]', N'IsShipped') IS NULL ALTER TABLE [dbo].[DefinitionVersions] ADD [IsShipped] bit NOT NULL CONSTRAINT [DF_DefinitionVersions_IsShipped] DEFAULT (0);");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
ALTER TABLE [dbo].[DefinitionVersions] DROP CONSTRAINT [DF_DefinitionVersions_IsShipped];
ALTER TABLE [dbo].[DefinitionVersions] DROP COLUMN [IsShipped], [DescriptionJson], [TitleJson];");
        }
    }
}
