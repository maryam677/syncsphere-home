USE SmartHomeDB;
GO

IF OBJECT_ID('dbo.EnergyReadings', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.EnergyReadings
    (
        ReadingID INT IDENTITY(1,1)
            PRIMARY KEY,

        DeviceID INT NOT NULL,

        ReadingTime DATETIME2 NOT NULL
            DEFAULT SYSDATETIME(),

        EnergyKWh DECIMAL(16,8) NOT NULL,

        CONSTRAINT FK_EnergyReadings_Devices
            FOREIGN KEY (DeviceID)
            REFERENCES dbo.Devices(DeviceID),

        CONSTRAINT CK_EnergyReadings_Energy
            CHECK (EnergyKWh >= 0)
    );
END;
GO

SELECT * FROM dbo.EnergyReadings;