using System.Data;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal sealed record SecurityChange(string Type, string Message, string Severity, int? ZoneId,
    string? Room, int? DeviceId, bool Changed, bool Notified);

internal static class SecurityTransitions
{
    // "Security" is the legacy generic device category. Only its conventional camera name is inferred.
    internal const string Capabilities = """
        CASE
            WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN
                ('camera','security camera','smart camera','ip camera')
                OR (LOWER(LTRIM(RTRIM(D.DeviceType))) = 'security' AND LOWER(D.DeviceName) LIKE '%camera%')
                THEN 'Camera'
            WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN
                ('lock','smart lock','door lock','smart door lock') THEN 'Lock'
            WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN
                ('motion sensor','smart motion sensor','pir sensor','motion detector') THEN 'Motion'
            WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN
                ('door sensor','window sensor','door window sensor','contact sensor','door and window sensor','door contact sensor','window contact sensor')
                THEN 'Door'
            WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN
                ('alarm','security alarm','siren','smoke detector','smoke alarm','security') THEN 'Safety'
        END
        """;

    internal static async Task<SecurityChange> ApplyAsync(SqlConnection connection, int userId, string action,
        int? zoneId, int? deviceId, int? roomId, bool automatic, string? body, string severity, CancellationToken token)
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token)
            .ConfigureAwait(false);
        using var command = new SqlCommand($"""
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            DECLARE @Lock int, @LockName nvarchar(255) = CONCAT(N'SmartHome.Security.', @UserID);
            EXEC @Lock = sys.sp_getapplock @Resource=@LockName, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=2500;
            IF @Lock < 0 THROW 50003, 'Security settings are busy. Try again.', 1;

            DECLARE @Now datetime2 = SYSDATETIME(), @Armed bit = 0, @Auto bit = 0,
                @ArmedAt datetime2, @Event nvarchar(50) = N'', @Description nvarchar(250) = N'',
                @RoomName nvarchar(100), @DeviceName nvarchar(100), @Notify bit = 0, @Changed bit = 0,
                @Trigger bit = 0, @TriggerId int, @TriggerZone int, @ClearId int = 0,
                @SensorType varchar(10), @Prior nvarchar(250), @PriorTime datetime2;

            SELECT @Armed=IsArmed, @Auto=AutoSimulateEvents, @ArmedAt=UpdatedAt
            FROM dbo.SecuritySettings WHERE UserID=@UserID;

            IF @DeviceID IS NOT NULL AND @Action NOT IN
                ('LOCK','UNLOCK','CAMERA_ON','CAMERA_OFF','DOOR_OPENED','DOOR_CLOSED','MOTION_DETECTED')
                THROW 50005, 'This action does not accept a device target.', 1;
            IF @Automatic=1 AND @Action NOT IN ('MOTION_DETECTED','DOOR_OPENED','DOOR_CLOSED')
                THROW 50005, 'Unsupported automatic action.', 1;

            IF @Action='ZONE_ADD'
            BEGIN
                IF NOT EXISTS(SELECT 1 FROM dbo.Rooms WHERE RoomID=@RoomID AND UserID=@UserID)
                    THROW 50005, 'Select a room belonging to your account.', 1;
                INSERT dbo.SecurityZones(RoomID, Description, IsSecure)
                SELECT @RoomID, @Body, 0 WHERE NOT EXISTS(SELECT 1 FROM dbo.SecurityZones WHERE RoomID=@RoomID);
                IF @@ROWCOUNT > 0 SET @Changed=1;
                SET @Description=IIF(@Changed=1,N'Monitoring zone configured.',N'This room already has a monitoring zone.');
                GOTO Completed;
            END;

            IF @ZoneID IS NOT NULL AND NOT EXISTS(
                SELECT 1 FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
                WHERE Z.ZoneID=@ZoneID AND R.UserID=@UserID)
                THROW 50005, 'Security zone is unavailable for this account.', 1;

            IF @Action IN ('ZONE_EDIT','ZONE_REMOVE')
            BEGIN
                IF @ZoneID IS NULL THROW 50005, 'Select a security zone.', 1;
                IF @Action='ZONE_EDIT'
                BEGIN
                    UPDATE dbo.SecurityZones SET Description=@Body WHERE ZoneID=@ZoneID;
                    SET @Description=N'Zone description saved.';
                END
                ELSE
                BEGIN
                    IF EXISTS(SELECT 1 FROM dbo.SecurityEvents WHERE ZoneID=@ZoneID)
                        THROW 50005, 'This zone has history and cannot be removed without deleting it.', 1;
                    DELETE dbo.SecurityZones WHERE ZoneID=@ZoneID;
                    SET @Description=N'Empty zone removed.';
                END;
                SET @Changed=1;
                GOTO Completed;
            END;

            IF @Action IN ('AUTO_ON','AUTO_OFF')
            BEGIN
                UPDATE dbo.SecuritySettings SET AutoSimulateEvents=IIF(@Action='AUTO_ON',1,0) WHERE UserID=@UserID;
                IF @@ROWCOUNT=0 INSERT dbo.SecuritySettings(UserID, AutoSimulateEvents)
                    VALUES(@UserID,IIF(@Action='AUTO_ON',1,0));
                SET @Changed=1;
                SET @Description=N'Automatic simulation preference saved.';
                GOTO Completed;
            END;

            SELECT TOP(1) @TriggerId=E.EventID, @TriggerZone=E.ZoneID FROM dbo.SecurityEvents E
            JOIN dbo.SecurityZones Z ON Z.ZoneID=E.ZoneID JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
            WHERE R.UserID=@UserID AND E.EventType='AlarmTriggered' AND E.EventTime>=@ArmedAt
            ORDER BY E.EventTime DESC,E.EventID DESC;
            SELECT @ClearId=COALESCE(MAX(E.EventID),0) FROM dbo.SecurityEvents E
            JOIN dbo.SecurityZones Z ON Z.ZoneID=E.ZoneID JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
            WHERE R.UserID=@UserID AND E.EventType='AlarmCleared';
            IF @TriggerId<=@ClearId SET @TriggerId=NULL;

            IF @Automatic=1 AND (@Armed=0 OR @Auto=0 OR @TriggerId IS NOT NULL OR EXISTS(
                SELECT 1 FROM dbo.SecurityEvents E JOIN dbo.SecurityZones Z ON Z.ZoneID=E.ZoneID
                JOIN dbo.Rooms R ON R.RoomID=Z.RoomID WHERE R.UserID=@UserID
                    AND E.EventType IN ('Door','Motion') AND E.EventTime>DATEADD(second,-15,@Now)
                    AND E.EventDescription LIKE '[[]Simulated] %'))
                GOTO Completed;

            IF @Action IN ('ARM','DISARM')
            BEGIN
                IF @Armed=IIF(@Action='ARM',1,0) GOTO Completed;
                IF @Action='ARM' AND NOT EXISTS (
                    SELECT 1 FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
                    JOIN dbo.Devices D ON D.RoomID=R.RoomID
                    WHERE R.UserID=@UserID AND D.IsOnline=1 AND D.IsOn=1 AND {Capabilities} IN ('Motion','Door'))
                    THROW 50005, 'Arming requires at least one powered, online sensor in a configured zone.', 1;

                UPDATE dbo.SecuritySettings SET IsArmed=IIF(@Action='ARM',1,0),UpdatedAt=@Now WHERE UserID=@UserID;
                IF @@ROWCOUNT=0 INSERT dbo.SecuritySettings(UserID,IsArmed,UpdatedAt) VALUES(@UserID,1,@Now);
                SET @Event=IIF(@Action='ARM','AlarmArmed','AlarmDisarmed');
                SET @Description=IIF(@Action='ARM',N'Simulated monitoring armed; unavailable sensors are not monitored.',
                    N'Simulated monitoring disarmed; device power and locks unchanged.');
                SET @Severity='Info';
            END
            ELSE IF @Action IN ('CLEAR_ALARM','ACK_ALARM')
            BEGIN
                IF @TriggerId IS NULL GOTO Completed;
                IF @Action='ACK_ALARM' AND EXISTS(SELECT 1 FROM dbo.SecurityEvents E
                    JOIN dbo.SecurityZones Z ON Z.ZoneID=E.ZoneID JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
                    WHERE R.UserID=@UserID AND E.EventType='AlarmAcknowledged' AND E.EventID>@TriggerId)
                    GOTO Completed;
                SET @ZoneID=@TriggerZone;
                SET @Event=IIF(@Action='CLEAR_ALARM','AlarmCleared','AlarmAcknowledged');
                SET @Description=IIF(@Action='CLEAR_ALARM',N'Simulated alarm cleared',N'Simulated alarm acknowledged');
                SET @Severity='Info';
            END
            ELSE IF @Action='MANUAL_ALERT'
            BEGIN
                IF NULLIF(LTRIM(RTRIM(@Body)),N'') IS NULL THROW 50005, 'Enter an alert message.', 1;
                SET @Event='SecurityAlert';
                SET @Description=@Body;
            END
            ELSE IF @Action='RESET_ZONE'
            BEGIN
                IF @ZoneID IS NULL THROW 50005, 'Select a security zone.', 1;
                IF (SELECT TOP(1) E.EventType FROM dbo.SecurityEvents E WHERE E.ZoneID=@ZoneID
                    AND E.EventType IN ('Reset','Motion','Door') ORDER BY E.EventTime DESC,E.EventID DESC)='Reset'
                    GOTO Completed;
                UPDATE dbo.SecurityZones SET IsSecure=0 WHERE ZoneID=@ZoneID;
                SET @Event='Reset';
                SET @Description=N'[Simulated] Sensor observations cleared';
                SET @Severity='Info';
            END
            ELSE
            BEGIN
                SET @SensorType=CASE WHEN @Action='MOTION_DETECTED' THEN 'Motion'
                    WHEN @Action IN ('DOOR_OPENED','DOOR_CLOSED') THEN 'Door'
                    WHEN @Action IN ('LOCK','UNLOCK') THEN 'Lock' WHEN @Action IN ('CAMERA_ON','CAMERA_OFF') THEN 'Camera' END;
                IF @SensorType IS NULL THROW 50005, 'Unsupported security action.', 1;
                IF @ZoneID IS NULL AND @DeviceID IS NULL THROW 50005, 'Select a zone or device.', 1;

                SELECT TOP(1) @DeviceID=D.DeviceID, @DeviceName=D.DeviceName, @ZoneID=Z.ZoneID, @RoomName=R.RoomName
                FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID=D.RoomID
                LEFT JOIN dbo.SecurityZones Z ON Z.RoomID=R.RoomID
                WHERE R.UserID=@UserID AND (@ZoneID IS NULL OR Z.ZoneID=@ZoneID)
                    AND (@DeviceID IS NULL OR @DeviceID=D.DeviceID) AND D.IsOnline=1
                    AND (@SensorType='Camera' OR D.IsOn=1)
                    AND (@SensorType='Camera' OR Z.ZoneID IS NOT NULL)
                    AND {Capabilities}=@SensorType
                ORDER BY D.DeviceID;
                IF @DeviceName IS NULL THROW 50005, 'No eligible online device is available for this action.', 1;

                IF @SensorType='Camera'
                BEGIN
                    UPDATE dbo.Devices SET IsOn=IIF(@Action='CAMERA_ON',1,0)
                    WHERE DeviceID=@DeviceID AND IsOn<>IIF(@Action='CAMERA_ON',1,0);
                    IF @@ROWCOUNT=0 GOTO Completed;
                    SET @Event='Camera';
                    SET @Description=IIF(@Action='CAMERA_ON',N'Camera turned on',N'Camera turned off');
                END
                ELSE
                BEGIN
                    SET @Event=@SensorType;
                    SET @Description=CASE @Action WHEN 'MOTION_DETECTED' THEN N'[Simulated] Motion detected'
                        WHEN 'DOOR_OPENED' THEN N'[Simulated] Door opened' WHEN 'DOOR_CLOSED' THEN N'[Simulated] Door closed'
                        WHEN 'LOCK' THEN N'[Simulated] Locked' ELSE N'[Simulated] Unlocked' END;
                    SELECT TOP(1) @Prior=EventDescription,@PriorTime=EventTime FROM dbo.SecurityEvents
                    WHERE ZoneID=@ZoneID AND ((DeviceID=@DeviceID AND EventType=@Event)
                        OR (@Event IN ('Motion','Door') AND EventType='Reset'))
                    ORDER BY EventTime DESC,EventID DESC;
                    IF @Description=@Prior AND (@Event<>'Motion' OR @PriorTime>DATEADD(second,-6,@Now))
                        GOTO Completed;
                    IF @Event='Door'
                        UPDATE dbo.SecurityZones SET IsSecure=IIF(@Action='DOOR_CLOSED',1,0) WHERE ZoneID=@ZoneID;
                    IF @Action IN ('MOTION_DETECTED','DOOR_OPENED') AND @Armed=1 AND @TriggerId IS NULL
                        SET @Trigger=1;
                END;
                SET @Severity=IIF(@Action IN ('MOTION_DETECTED','DOOR_OPENED','UNLOCK'),'Warning','Info');
            END;

            IF @ZoneID IS NULL AND @Event<>'Camera'
                SELECT TOP(1) @ZoneID=Z.ZoneID FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
                WHERE R.UserID=@UserID ORDER BY Z.ZoneID;
            IF @ZoneID IS NULL AND @Event<>'Camera' THROW 50005, 'Configure a security zone first.', 1;
            IF @Action='MANUAL_ALERT' AND EXISTS(SELECT 1 FROM dbo.SecurityEvents
                WHERE ZoneID=@ZoneID AND EventType='SecurityAlert' AND EventDescription=@Description
                    AND Severity=@Severity AND EventTime>=DATEADD(second,-5,@Now))
            BEGIN
                SET @Description=N'Identical alert already recorded.';
                GOTO Completed;
            END;
            IF @ZoneID IS NOT NULL
                INSERT dbo.SecurityEvents(ZoneID,DeviceID,EventType,EventDescription,Severity,EventTime)
                VALUES(@ZoneID,@DeviceID,@Event,@Description,@Severity,@Now);
            IF @Trigger=1
            BEGIN
                SET @Event='AlarmTriggered';
                SET @Severity='Critical';
                SET @Description=CONCAT(@Description,N' — simulated alarm triggered');
                INSERT dbo.SecurityEvents(ZoneID,DeviceID,EventType,EventDescription,Severity,EventTime)
                VALUES(@ZoneID,@DeviceID,@Event,@Description,@Severity,@Now);
            END;
            SELECT @RoomName=R.RoomName FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
            WHERE Z.ZoneID=@ZoneID;

            INSERT dbo.Notifications(UserID,Title,Message,NotificationType,IsRead,CreatedAt)
            SELECT @UserID,LEFT(CONCAT(N'Security · ',@Event),100),
                LEFT(CONCAT(@Description,
                    IIF(@DeviceName IS NULL,N'',CONCAT(N' · ',@DeviceName)),
                    IIF(@RoomName IS NULL,N'',CONCAT(N' · ',@RoomName)),
                    N' · ',@Severity),500),N'Security',0,@Now
            FROM dbo.UserSettings WHERE UserID=@UserID AND SecurityAlerts=1;
            IF @@ROWCOUNT>0 SET @Notify=1;
            SET @Changed=1;

            Completed:
            SELECT @Event,COALESCE(NULLIF(@Description,N''),N'Security state already current.'),
                @Severity,@ZoneID,@RoomName,@DeviceID,@Changed,@Notify;
            """, connection, transaction);
        command.Parameters.Add("@UserID", SqlDbType.Int).Value = userId;
        command.Parameters.Add("@Action", SqlDbType.NVarChar, 24).Value = action;
        command.Parameters.Add("@ZoneID", SqlDbType.Int).Value = (object?)zoneId ?? DBNull.Value;
        command.Parameters.Add("@DeviceID", SqlDbType.Int).Value = (object?)deviceId ?? DBNull.Value;
        command.Parameters.Add("@RoomID", SqlDbType.Int).Value = (object?)roomId ?? DBNull.Value;
        command.Parameters.Add("@Automatic", SqlDbType.Bit).Value = automatic;
        command.Parameters.Add("@Body", SqlDbType.NVarChar, 250).Value = (object?)body ?? DBNull.Value;
        command.Parameters.Add("@Severity", SqlDbType.NVarChar, 20).Value = severity;
        SecurityChange result;
        await using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            await reader.ReadAsync(token).ConfigureAwait(false);
            result = new SecurityChange(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5), reader.GetBoolean(6), reader.GetBoolean(7));
        }
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return result;
    }
}
