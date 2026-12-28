using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>Only definitions read and write these 18 tables; their classes left the EF model. Tables, rows, indexes and foreign keys stay: only the snapshot moves.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261228090000_Scrum1485ForgetTableClasses")]
    public partial class Scrum1485ForgetTableClasses : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
