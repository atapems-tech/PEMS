using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>Only definitions, imports and data packages read and write these 75 tables, by their name; their classes left the EF model. Tables, rows,
    /// indexes and foreign keys stay: only the snapshot moves.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261228180000_Scrum1498ForgetTableClasses")]
    public partial class Scrum1498ForgetTableClasses : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
