-- The way back of the conversions a start ran on this database (PEMS.Persistence/Definitions/Conversion): the statements they wrote into
-- [dbo].[ConversionUndo], from the last to the first, in one transaction. Take a backup, stop the program, run this, then start the version before.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @id int = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo]), @undo nvarchar(max), @old nvarchar(max);
WHILE @id IS NOT NULL
BEGIN
  SELECT @undo = [Undo], @old = [Old] FROM [dbo].[ConversionUndo] WHERE [Id] = @id;
  EXEC sys.sp_executesql @undo, N'@old nvarchar(max)', @old;
  SET @id = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo] WHERE [Id] < @id);
END;
UPDATE [dbo].[DefinitionStamps] SET [Value] = [Value] + 1;
DELETE FROM [dbo].[AppliedPackages] WHERE [Kind] = N'conversion';
DELETE FROM [dbo].[ConversionUndo];
COMMIT TRANSACTION;
