IF COL_LENGTH(N'dbo.Intervencions', N'volunteerUserIdsJson') IS NULL
BEGIN
  ALTER TABLE [dbo].[Intervencions] ADD [volunteerUserIdsJson] NVARCHAR(MAX) NOT NULL CONSTRAINT [DF_Intervencions_volunteerUserIdsJson] DEFAULT N'[]';
END
