BEGIN TRY
BEGIN TRAN;

IF COL_LENGTH(N'[dbo].[Role]', N'isManteniment') IS NULL
  ALTER TABLE [dbo].[Role] ADD [isManteniment] BIT NOT NULL CONSTRAINT [Role_isManteniment_df] DEFAULT 0;

IF NOT EXISTS (SELECT 1 FROM [Messaging].[Configuration] WHERE [key] = N'itv-expiry-reminder')
  INSERT INTO [Messaging].[Configuration] (
    [key], [name], [titleTemplate], [bodyTemplate], [audienceRuleJson], [enabled], [createdAt], [updatedAt]
  )
  VALUES (
    N'itv-expiry-reminder',
    N'ITV prop de caducar - Manteniment',
    N'Hi han vehicles amb la ITV prop de caducar',
    N'Revisa d''actualitzar-ho a la app o de demanar cita previa.',
    N'{"messageKind":"itv-expiry","timing":"weekly","recipientSelector":{"response":"all","roles":{"include":["manteniment"],"exclude":[]}}}',
    1,
    SYSUTCDATETIME(),
    SYSUTCDATETIME()
  );

COMMIT TRAN;
END TRY
BEGIN CATCH
  IF @@TRANCOUNT > 0 ROLLBACK TRAN;
  THROW;
END CATCH;
