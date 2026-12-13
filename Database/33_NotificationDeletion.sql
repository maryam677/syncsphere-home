-- Select the intended SyncSphere database in SSMS or specify sqlcmd -d.
GO
SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO
-- Run against the SyncSphere database selected in the SQL session.
IF OBJECT_ID(N'dbo.DeletedNotificationKeys', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DeletedNotificationKeys
    (
        UserID int NOT NULL,
        EventKey binary(32) NOT NULL,
        CONSTRAINT PK_DeletedNotificationKeys PRIMARY KEY (UserID, EventKey),
        CONSTRAINT FK_DeletedNotificationKeys_Users FOREIGN KEY (UserID)
            REFERENCES dbo.Users(UserID) ON DELETE CASCADE
    );
END;
GO
CREATE OR ALTER FUNCTION dbo.NotificationEventKey
(
    @Title nvarchar(100), @Message nvarchar(500),
    @Type nvarchar(50), @CreatedAt datetime2(7)
)
RETURNS binary(32)
WITH SCHEMABINDING
AS
BEGIN
    RETURN HASHBYTES('SHA2_256', CONCAT(CONVERT(nvarchar(33), @CreatedAt, 126),
        N'|', DATALENGTH(@Title), N':', @Title,
        N'|', DATALENGTH(@Message), N':', @Message,
        N'|', DATALENGTH(@Type), N':', @Type));
END;
GO

