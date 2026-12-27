using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>The definitions own these fifty tables (adopt.table); their classes left the EF model. Tables, rows, indexes and foreign keys stay: only the snapshot moves.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261227090000_Scrum1480ForgetTableClasses")]
    public partial class Scrum1480ForgetTableClasses : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
