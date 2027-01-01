-- The way back from the archive (PEMS.Persistence/Definitions/Conversion/Archive.cs): what was moved into the schema [archive] stands again where it stood,
-- from the last to the first, in one transaction. Take a backup, stop the program, run this, then start the version before; the same version would move it
-- again at its next start. conversion-undo.sql brings this back too, with everything else the conversions did.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @id int = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo] WHERE [Step] LIKE N'leftovers%'), @undo nvarchar(max);
WHILE @id IS NOT NULL
BEGIN
  SELECT @undo = [Undo] FROM [dbo].[ConversionUndo] WHERE [Id] = @id;
  EXEC sys.sp_executesql @undo;
  SET @id = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo] WHERE [Id] < @id AND [Step] LIKE N'leftovers%');
END;
UPDATE [dbo].[DefinitionStamps] SET [Value] = [Value] + 1;
DELETE FROM [dbo].[AppliedPackages] WHERE [Kind] = N'conversion' AND [PackageHash] LIKE N'leftovers%';
DELETE FROM [dbo].[ConversionUndo] WHERE [Step] LIKE N'leftovers%';
COMMIT TRANSACTION;
