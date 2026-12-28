using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1491: no page, action or report names these three columns, so their fields leave the models. The columns refuse an empty value: the database now writes what a new row got until now (the
    /// time it is made, no and no). Stored rows are not touched.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261228140000_Scrum1491DefaultsOfUnnamedColumns")]
    public partial class Scrum1491DefaultsOfUnnamedColumns : Migration
    {
        private static readonly (string Table, string Column, string Value)[] Defaults =
        [
            ("BidNegotiations", "NegotiationDate", "SYSDATETIME()"),
            ("MaterialItems", "IsSerialized", "0"),
            ("MaterialItems", "IsBatchControlled", "0"),
        ];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column, value) in Defaults)
                migrationBuilder.Sql($"IF NOT EXISTS (SELECT 1 FROM sys.default_constraints d WHERE d.parent_object_id = OBJECT_ID(N'dbo.{table}') AND COL_NAME(d.parent_object_id, d.parent_column_id) = N'{column}') "
                    + $"ALTER TABLE [dbo].[{table}] ADD CONSTRAINT [DF_{table}_{column}] DEFAULT ({value}) FOR [{column}];");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column, _) in Defaults)
                migrationBuilder.Sql($"IF OBJECT_ID(N'dbo.DF_{table}_{column}', N'D') IS NOT NULL ALTER TABLE [dbo].[{table}] DROP CONSTRAINT [DF_{table}_{column}];");
        }
    }
}
