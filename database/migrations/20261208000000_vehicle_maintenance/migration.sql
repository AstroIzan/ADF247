BEGIN TRY
BEGIN TRAN;

IF COL_LENGTH(N'dbo.Vehicles', N'itvDate') IS NULL
  ALTER TABLE [dbo].[Vehicles] ADD [itvDate] DATE NULL;
IF COL_LENGTH(N'dbo.Vehicles', N'itvUpdatedAt') IS NULL
  ALTER TABLE [dbo].[Vehicles] ADD [itvUpdatedAt] DATETIME2 NULL;
IF COL_LENGTH(N'dbo.Vehicles', N'itvUpdatedByNCarnet') IS NULL
  ALTER TABLE [dbo].[Vehicles] ADD [itvUpdatedByNCarnet] NVARCHAR(50) NULL;
IF COL_LENGTH(N'dbo.Vehicles', N'kmsUpdatedAt') IS NULL
  ALTER TABLE [dbo].[Vehicles] ADD [kmsUpdatedAt] DATETIME2 NULL;
IF COL_LENGTH(N'dbo.Vehicles', N'kmsUpdatedByNCarnet') IS NULL
  ALTER TABLE [dbo].[Vehicles] ADD [kmsUpdatedByNCarnet] NVARCHAR(50) NULL;

IF OBJECT_ID(N'[dbo].[VehicleNotes]', N'U') IS NULL
BEGIN
  CREATE TABLE [dbo].[VehicleNotes] (
    [id] INT NOT NULL IDENTITY(1,1),
    [adfId] INT NOT NULL,
    [vehicleId] INT NOT NULL,
    [text] NVARCHAR(1000) NOT NULL,
    [createdByNCarnet] NVARCHAR(50) NOT NULL,
    [createdAt] DATETIME2 NOT NULL CONSTRAINT [VehicleNotes_createdAt_df] DEFAULT SYSUTCDATETIME(),
    [isCompleted] BIT NOT NULL CONSTRAINT [VehicleNotes_isCompleted_df] DEFAULT 0,
    [completedAt] DATETIME2 NULL,
    [completedByNCarnet] NVARCHAR(50) NULL,
    CONSTRAINT [VehicleNotes_pkey] PRIMARY KEY CLUSTERED ([id]),
    CONSTRAINT [VehicleNotes_adfId_fkey] FOREIGN KEY ([adfId]) REFERENCES [dbo].[ADF]([id]),
    CONSTRAINT [VehicleNotes_vehicleId_fkey] FOREIGN KEY ([vehicleId]) REFERENCES [dbo].[Vehicles]([id]) ON DELETE CASCADE
  );
  CREATE NONCLUSTERED INDEX [VehicleNotes_adfId_vehicleId_idx] ON [dbo].[VehicleNotes]([adfId], [vehicleId]);
END;

COMMIT TRAN;
END TRY
BEGIN CATCH
  IF @@TRANCOUNT > 0 ROLLBACK TRAN;
  THROW;
END CATCH;
