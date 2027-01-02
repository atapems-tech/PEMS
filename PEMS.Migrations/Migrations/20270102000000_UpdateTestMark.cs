using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>Only on the branch <c>update-test</c> (docs/guidelines/05), never in main: a table and a row that show that an update ran its migration.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20270102000000_UpdateTestMark")]
    public partial class UpdateTestMark : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
CREATE TABLE [dbo].[UpdateTestMark] ([Id] int NOT NULL PRIMARY KEY, [Text] nvarchar(50) NOT NULL);
INSERT [dbo].[UpdateTestMark] ([Id], [Text]) VALUES (1, N'The update ran its migration.');");

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE [dbo].[UpdateTestMark];");
    }
}
