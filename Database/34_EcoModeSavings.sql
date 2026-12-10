-- Run with the SyncSphere database selected. Existing readings retain NULL savings.
IF COL_LENGTH(N'dbo.EnergyReadings', N'EcoSavingsKWh') IS NULL
    ALTER TABLE dbo.EnergyReadings ADD EcoSavingsKWh decimal(16,8) NULL;
GO
