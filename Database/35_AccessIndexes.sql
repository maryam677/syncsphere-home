-- Select the application database before running. Existing rows are preserved.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Rooms') AND name='IX_Rooms_UserName')
    CREATE INDEX IX_Rooms_UserName ON dbo.Rooms (UserID, RoomName);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Devices') AND name='IX_Devices_RoomName')
    CREATE INDEX IX_Devices_RoomName ON dbo.Devices (RoomID, DeviceName);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.EnergyReadings') AND name='IX_EnergyReadings_DeviceTime')
    CREATE INDEX IX_EnergyReadings_DeviceTime ON dbo.EnergyReadings (DeviceID, ReadingTime);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Notifications') AND name='IX_Notifications_UserRead')
    CREATE INDEX IX_Notifications_UserRead ON dbo.Notifications (UserID, IsRead, CreatedAt DESC);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.SecurityEvents') AND name='IX_SecurityEvents_ZoneTime')
    CREATE INDEX IX_SecurityEvents_ZoneTime ON dbo.SecurityEvents (ZoneID, EventTime DESC);
GO
