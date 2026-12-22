using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250LetterCounters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2f): the department numbers of letters (ENG-2026-00042) are made by the platform counter "Letter" (scope "ENG-2026"), from the number pattern of the model
            // correspondence.letter and from LetterNumberingService alike. The counters the old table LetterNumberSequences kept for the departments (a scope of upper-case letters and digits; the
            // "-IN" scopes of the incoming register keep their own table) are copied once, so the next number goes on where the old one stopped and never repeats. A counter that already exists
            // is left as it is. The model snapshot is unchanged.
            migrationBuilder.Sql(@"
INSERT INTO [NumberingSequences] ([DocumentType], [ScopeKey], [CurrentValue], [Prefix], [PadWidth], [IncludeScopeInFormat], [CreatedDate])
SELECT 'Letter', s.[Scope] + '-' + CAST(s.[Year] AS nvarchar(10)), s.[LastValue], 'Letter', 1, 1, SYSDATETIME()
FROM [LetterNumberSequences] s
WHERE s.[Scope] NOT LIKE '%[^A-Z0-9]%'
  AND NOT EXISTS (SELECT 1 FROM [NumberingSequences] n WHERE n.[DocumentType] = 'Letter' AND n.[ScopeKey] = s.[Scope] + '-' + CAST(s.[Year] AS nvarchar(10)));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [NumberingSequences] WHERE [DocumentType] = 'Letter';");
        }
    }
}
