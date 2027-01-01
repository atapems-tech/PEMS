using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>The old store of the rights switched one shipped grant off at every start: the head of a maintenance discipline may hold a work order. It is
    /// switched on once; afterwards the page of the rights decides. A new database has the grant from its definition.</summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20270101090000_Scrum1401DisciplineHeadHolds")]
    public partial class Scrum1401DisciplineHeadHolds : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
UPDATE g SET g.[IsActive] = 1
FROM [dbo].[RolePermissionGrants] g
JOIN [dbo].[AspNetRoles] r ON r.[Id] = g.[RoleId]
JOIN [dbo].[Permissions] p ON p.[PermissionId] = g.[PermissionId]
WHERE r.[Name] = N'MNT.DisciplineHead' AND p.[Name] = N'WorkOrder.Hold' AND g.[IsActive] = 0;");

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
