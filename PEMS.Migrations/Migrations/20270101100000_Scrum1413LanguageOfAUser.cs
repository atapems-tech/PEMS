using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>The language a user reads in, so a notification is written in the language of its receiver.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20270101100000_Scrum1413LanguageOfAUser")]
    public partial class Scrum1413LanguageOfAUser : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.AddColumn<string>(name: "Language", table: "AspNetUsers", type: "nvarchar(5)", maxLength: 5, nullable: true);

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(name: "Language", table: "AspNetUsers");
    }
}
