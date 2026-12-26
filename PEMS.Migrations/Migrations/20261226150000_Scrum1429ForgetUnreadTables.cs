using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1429: 65 tables are owned by their models in the definitions (adopt.table), and nothing read their entity classes any more; the saved filters gave way to the saved views of a grid. So 66
    /// classes left the EF model. The tables, their rows, indexes and foreign keys stay as they are: this migration only moves the model snapshot and changes nothing in the database.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261226150000_Scrum1429ForgetUnreadTables")]
    public partial class Scrum1429ForgetUnreadTables : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
