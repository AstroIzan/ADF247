BEGIN TRY
BEGIN TRAN;

IF NOT EXISTS (SELECT 1 FROM [Messaging].[Configuration] WHERE [key] = N'itv-expired-reminder')
  INSERT INTO [Messaging].[Configuration] (
    [key], [name], [titleTemplate], [bodyTemplate], [audienceRuleJson], [enabled], [createdAt], [updatedAt]
  )
  VALUES (
    N'itv-expired-reminder',
    N'ITV caducada - Manteniment',
    N'Hi ha un vehicle amb la ITV caducada',
    N'Revisa d''actualitzar-ho a la app o de demanar cita previa.',
    N'{"messageKind":"itv-expired","timing":"weekly","recipientSelector":{"response":"all","roles":{"include":["manteniment","cap-operatiu","cap-colla"],"exclude":[]}}}',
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
