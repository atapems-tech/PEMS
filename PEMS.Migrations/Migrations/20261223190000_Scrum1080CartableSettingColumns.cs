using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Context;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <summary>
    /// SCRUM-1080: the model correspondence.cartable-setting adopts LetterUserSettings by name (its entity class left the EF model): each setting is a column of its own, filled once from the old
    /// SettingsJson, which stays as it was and is no longer written. A value the old code did not accept becomes its default, as the old read did.
    /// </summary>
    [DbContext(typeof(PEMSDbContext))]
    [Migration("20261223190000_Scrum1080CartableSettingColumns")]
    public partial class Scrum1080CartableSettingColumns : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[LetterUserSettings]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LetterUserSettings', N'DefaultView') IS NULL
BEGIN
    ALTER TABLE [dbo].[LetterUserSettings] ADD [DefaultView] nvarchar(20) NULL, [Density] nvarchar(20) NULL, [HiddenColumns] nvarchar(200) NULL, [FrozenColumns] int NULL,
        [OpenPreviewPane] bit NULL, [ConfirmTrash] bit NULL, [MarkReadOnOpen] bit NULL, [PageSize] int NULL;
    ALTER TABLE [dbo].[LetterUserSettings] ALTER COLUMN [SettingsJson] nvarchar(max) NULL;
    EXEC(N'
UPDATE s SET
    [DefaultView] = CASE WHEN JSON_VALUE(j.[doc], ''$.View'') = ''thread'' THEN N''thread'' ELSE N''flat'' END,
    [Density] = CASE WHEN JSON_VALUE(j.[doc], ''$.Density'') = ''dense'' THEN N''dense'' ELSE N''normal'' END,
    [HiddenColumns] = CASE WHEN JSON_QUERY(j.[doc], ''$.HiddenColumns'') IS NULL THEN N''discipline,attachments,lastActivity''
        ELSE LEFT(REPLACE(REPLACE(REPLACE(REPLACE(JSON_QUERY(j.[doc], ''$.HiddenColumns''), ''['', ''''), '']'', ''''), ''""'', ''''), '' '', ''''), 200) END,
    [FrozenColumns] = CASE WHEN TRY_CONVERT(int, JSON_VALUE(j.[doc], ''$.FrozenColumns'')) BETWEEN 0 AND 3 THEN TRY_CONVERT(int, JSON_VALUE(j.[doc], ''$.FrozenColumns''))
        WHEN TRY_CONVERT(int, JSON_VALUE(j.[doc], ''$.FrozenColumns'')) > 3 THEN 3 ELSE 0 END,
    [OpenPreviewPane] = CASE WHEN JSON_VALUE(j.[doc], ''$.OpenPreviewPane'') = ''false'' THEN 0 ELSE 1 END,
    [ConfirmTrash] = CASE WHEN JSON_VALUE(j.[doc], ''$.ConfirmTrash'') = ''false'' THEN 0 ELSE 1 END,
    [MarkReadOnOpen] = CASE WHEN JSON_VALUE(j.[doc], ''$.MarkReadOnOpen'') = ''false'' THEN 0 ELSE 1 END,
    [PageSize] = CASE WHEN JSON_VALUE(j.[doc], ''$.PageSize'') IN (''20'', ''50'', ''100'') THEN CONVERT(int, JSON_VALUE(j.[doc], ''$.PageSize'')) ELSE 50 END
FROM [dbo].[LetterUserSettings] s
CROSS APPLY (SELECT CASE WHEN ISJSON(s.[SettingsJson]) = 1 THEN s.[SettingsJson] ELSE N''{}'' END AS [doc]) j;');
END
IF OBJECT_ID(N'[dbo].[LetterUserSettings]', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.default_constraints
    WHERE [parent_object_id] = OBJECT_ID(N'[dbo].[LetterUserSettings]') AND [parent_column_id] = COLUMNPROPERTY(OBJECT_ID(N'[dbo].[LetterUserSettings]'), N'UpdatedDate', N'ColumnId'))
    ALTER TABLE [dbo].[LetterUserSettings] ADD CONSTRAINT [DF_LetterUserSettings_UpdatedDate] DEFAULT (GETDATE()) FOR [UpdatedDate];");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // the old column was never emptied: nothing is lost when the new columns stay
        }
    }
}
