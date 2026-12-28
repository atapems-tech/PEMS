-- The way back of the conversions a start ran on this database (PEMS.Persistence/Definitions/Conversion): the statements they wrote into
-- [dbo].[ConversionUndo], from the last to the first, in one transaction. Every definition then serves the version it served before; what was made or
-- published since stays as a retired version. Take a backup, stop the program, run this, then start the version before.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @rows nvarchar(max) = (SELECT [Old] FROM [dbo].[ConversionUndo] WHERE [Step] = N'rows');
UPDATE [dbo].[DefinitionVersions] SET [Status] = 3 WHERE [Status] <> 3 AND [DefinitionVersionId] > CONVERT(int, JSON_VALUE(@rows, '$.last'));
UPDATE [dbo].[Definitions] SET [PublishedVersionId] = NULL, [ShippedVersionId] = NULL WHERE @rows IS NOT NULL;
DECLARE @id int = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo] WHERE [Step] <> N'rows'), @undo nvarchar(max), @old nvarchar(max);
WHILE @id IS NOT NULL
BEGIN
  SELECT @undo = [Undo], @old = [Old] FROM [dbo].[ConversionUndo] WHERE [Id] = @id;
  EXEC sys.sp_executesql @undo, N'@old nvarchar(max)', @old;
  SET @id = (SELECT MAX([Id]) FROM [dbo].[ConversionUndo] WHERE [Id] < @id AND [Step] <> N'rows');
END;
UPDATE d SET [PublishedVersionId] = k.[published], [ShippedVersionId] = k.[shipped], [IsCustomized] = k.[customized], [TitleJson] = k.[title],
    [DescriptionJson] = k.[description]
  FROM [dbo].[Definitions] d INNER JOIN OPENJSON(@rows, '$.definitions') WITH ([id] int, [published] int, [shipped] int, [customized] bit,
    [title] nvarchar(max), [description] nvarchar(max)) k ON k.[id] = d.[DefinitionId];
UPDATE v SET [Status] = ISNULL(k.[status], 3)
  FROM [dbo].[DefinitionVersions] v LEFT JOIN OPENJSON(@rows, '$.versions') WITH ([id] int, [status] int) k ON k.[id] = v.[DefinitionVersionId]
  WHERE @rows IS NOT NULL AND v.[Status] <> ISNULL(k.[status], 3);
UPDATE [dbo].[DefinitionStamps] SET [Value] = [Value] + 1;
DELETE FROM [dbo].[AppliedPackages] WHERE [Kind] = N'conversion';
DELETE FROM [dbo].[ConversionUndo];
COMMIT TRANSACTION;
