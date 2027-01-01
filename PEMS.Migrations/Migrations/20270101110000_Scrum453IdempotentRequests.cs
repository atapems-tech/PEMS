using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>The creates of the REST API that carried an Idempotency-Key, with their first answer.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20270101110000_Scrum453IdempotentRequests")]
    public partial class Scrum453IdempotentRequests : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdempotentRequests",
                columns: table => new
                {
                    IdempotentRequestId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: true),
                    Location = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    ETag = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_IdempotentRequests", x => x.IdempotentRequestId));

            migrationBuilder.CreateIndex(name: "UX_IdempotentRequests_UserName_IdempotencyKey", table: "IdempotentRequests",
                columns: ["UserName", "IdempotencyKey"], unique: true);

            migrationBuilder.CreateIndex(name: "IX_IdempotentRequests_ExpiresAtUtc", table: "IdempotentRequests", column: "ExpiresAtUtc");
        }

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "IdempotentRequests");
    }
}
