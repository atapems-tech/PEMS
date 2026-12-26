using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1416: the audit log says of a secret property only that it changed (<see cref="SecretColumns"/>). Rows written before that held the old and the new value (password hashes, sign-in tokens, the
    /// password of a storage provider); they say the same now. The rows stay: who, what and when. A summary is "Name: old -> new", the fields parted by " | ".
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261226090000_Scrum1416AuditLogWithoutSecrets")]
    public partial class Scrum1416AuditLogWithoutSecrets : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DECLARE @secrets TABLE ([Id] int IDENTITY(1, 1), [Entity] nvarchar(100), [Field] nvarchar(100));
INSERT INTO @secrets VALUES
    (N'ApplicationUser', N'PasswordHash'), (N'ApplicationUser', N'SecurityStamp'), (N'User', N'PasswordHash'), (N'PasswordHistoryEntry', N'PasswordHash'),
    (N'StorageProvider', N'EncryptedPassword'), (N'IdentityUserToken`1', N'Value'), (N'IdentityUserLogin`1', N'ProviderKey');
DECLARE @id int = 1, @entity nvarchar(100), @field nvarchar(110);
WHILE EXISTS (SELECT 1 FROM @secrets WHERE [Id] = @id)
BEGIN
    SELECT @entity = [Entity], @field = [Field] + N': ' FROM @secrets WHERE [Id] = @id;
    UPDATE a SET [ChangedFieldsSummary] = STUFF(a.[ChangedFieldsSummary], f.[Start], CHARINDEX(N' | ', a.[ChangedFieldsSummary] + N' | ', f.[Start]) - f.[Start], @field + N'[changed]')
    FROM [dbo].[AuditLogs] a
    CROSS APPLY (SELECT CHARINDEX(N' | ' + @field, N' | ' + a.[ChangedFieldsSummary]) AS [Start]) f
    WHERE a.[EntityName] = @entity AND f.[Start] > 0;
    SET @id += 1;
END");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // the values are gone for good; there is no way back
        }
    }
}
