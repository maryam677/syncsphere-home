using System.Data;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace SmartHomeServer.Networking;

internal sealed class DomainRequestException(string message) : Exception(message);

internal sealed record DomainResult(string Message, object Event, object? Details = null);

internal sealed class SmartHomeCommands(string connectionString)
{
    private const string LightTypes =
        "('lighting','smart light','light','smart bulb','bulb','rgb light','color light','smart lighting','white light','dimmer','white bulb')";

    internal static string DefaultConnectionString =>
        Environment.GetEnvironmentVariable("SYNCSPHERE_SERVER_CONNECTION_STRING") ??
        @"Server=(localdb)\MSSQLLocalDB;Database=SmartHomeDB;Integrated Security=True;Encrypt=False;";

    public async Task<int?> AuthenticateAsync(JsonElement request, CancellationToken token)
    {
        string email = RequiredText(request, "email", 150);
        string password = RequiredText(request, "password", 256, trim: false);
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new DomainRequestException("Invalid account credentials.");

        await using var connection = await OpenAsync(token).ConfigureAwait(false);
        using var command = new SqlCommand("SELECT TOP (2) UserID, PasswordHash FROM dbo.Users WHERE Email = @Email", connection);
        Add(command, "@Email", SqlDbType.NVarChar, email, 150);
        int? userId = null;
        string? hash = null;
        await using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                userId = reader.GetInt32(0);
                hash = reader.GetString(1);
                if (await reader.ReadAsync(token).ConfigureAwait(false))
                    userId = null;
            }
        }

        // Verify a fixed dummy hash for unknown users too.
        const string dummyHash = "AAAAAAAAAAAAAAAAAAAAAA==:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
        bool valid = await Task.Run(() => PasswordHelper.VerifyPassword(password, hash ?? dummyHash), token)
            .ConfigureAwait(false);
        return valid ? userId : null;
    }

    public Task<DomainResult> ExecuteAsync(int userId, string type, string requestId, JsonElement request,
        CancellationToken token) => type switch
    {
        "ENERGY_SETTINGS_CHANGED" => Task.FromResult(new DomainResult(
            "Energy settings refresh sent.", new { type = "ENERGY_SETTINGS_CHANGED", requestId })),
        "NOTIFICATIONS_CHANGED" => Task.FromResult(new DomainResult(
            "Notification refresh sent.", new { type = "NOTIFICATIONS_CHANGED", requestId })),
        "LIGHTING_CONTROL" => LightingAsync(userId, requestId, request, token),
        "DEVICE_CONTROL" or "DEVICE_UPDATE" => DeviceAsync(userId, type, requestId, request, token),
        "SECURITY_ALERT" or "SECURITY_EVENT" => SecurityAsync(userId, requestId, request, token),
        _ => throw new DomainRequestException("Unsupported request type")
    };

    private async Task<DomainResult> LightingAsync(int userId, string requestId, JsonElement request,
        CancellationToken token)
    {
        string name = RequiredText(request, "action", 24);
        if (!Enum.TryParse<LightingAction>(name, ignoreCase: true, out var action) ||
            !string.Equals(action.ToString(), name, StringComparison.OrdinalIgnoreCase))
            throw new DomainRequestException("Unsupported lighting action.");

        var change = new LightingChange(action, PositiveId(request, "deviceId"), PositiveId(request, "roomId"),
            OptionalBoolean(request, "isOn"), OptionalInt(request, "brightness"), OptionalText(request, "color", 7),
            OptionalBoolean(request, "expectedPower"), OptionalInt(request, "expectedLevel"),
            OptionalText(request, "expectedColor", 7));

        change = action switch
        {
            LightingAction.Night => change with { Brightness = 20, Color = "#FFA45C" },
            LightingAction.Relax => change with { Brightness = 35, Color = "#A78BFA" },
            _ => change
        };

        if ((action == LightingAction.Power && change.On is null) ||
            (action == LightingAction.Brightness && change.Brightness is null) ||
            (action == LightingAction.Color && change.Color is null) ||
            (action is LightingAction.Favorite or LightingAction.Settings && change.DeviceId is null))
            throw new DomainRequestException("The lighting action is missing its target or value.");

        if (action is not (LightingAction.Night or LightingAction.Relax) &&
            ((change.On.HasValue && action != LightingAction.Power) ||
             (change.Brightness.HasValue && action is not (LightingAction.Brightness or LightingAction.Settings)) ||
             (change.Color != null && action is not (LightingAction.Color or LightingAction.Settings))))
            throw new DomainRequestException("The lighting values do not match the action.");

        await using var connection = await OpenAsync(token).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token)
            .ConfigureAwait(false);

        LightingResult result;
        try
        {
            result = await LightingRepository.ApplyChangeAsync(connection, transaction, userId, change, token)
                .ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            throw new DomainRequestException(ex.Message);
        }

        if (result.Matched == 0 || result.Online == 0 || result.Eligible == 0)
            throw new DomainRequestException(result.Matched == 0 ? "No matching lights are available for this account." :
                result.Online == 0 ? "The selected lights are offline." :
                "The light changed elsewhere or does not support this action.");

        string message = result.Changed == 0 ? "The selected lights already have these settings." :
            $"Updated {result.Changed} light(s).";
        bool notificationSaved = false;
        if (result.Changed > 0 && action is LightingAction.Power or LightingAction.Night or LightingAction.Relax)
        {
            string notificationMessage = message;
            if (change.DeviceId is int deviceId)
            {
                using var nameQuery = new SqlCommand("""
                    SELECT D.DeviceName FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                    WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
                    """, connection, transaction);
                Add(nameQuery, "@DeviceID", SqlDbType.Int, deviceId);
                Add(nameQuery, "@UserID", SqlDbType.Int, userId);
                if (await nameQuery.ExecuteScalarAsync(token).ConfigureAwait(false) is string deviceName &&
                    !string.IsNullOrWhiteSpace(deviceName))
                    notificationMessage = $"{deviceName}: {message}";
            }

            notificationSaved = await AddNotificationAsync(connection, transaction, userId,
                "Lighting", "Lighting updated", notificationMessage, token).ConfigureAwait(false);
        }
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new DomainResult(message, new
        {
            type = "LIGHTING_UPDATE", requestId, success = true, deviceId = change.DeviceId, roomId = change.RoomId,
            message, persistedToDatabase = true, persistedToNotifications = notificationSaved
        }, new { matched = result.Matched, online = result.Online, eligible = result.Eligible, changed = result.Changed });
    }

    private static int? OptionalInt(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number))
            throw new DomainRequestException($"{name} must be an integer.");
        return number;
    }

    private async Task<DomainResult> DeviceAsync(int userId, string type, string requestId, JsonElement request,
        CancellationToken token)
    {
        int deviceId = PositiveId(request, "deviceId") ?? throw new DomainRequestException("deviceId is required.");
        int? roomId = PositiveId(request, "roomId");
        bool? desiredPower = OptionalBoolean(request, "isOn");
        bool? desiredOnline = OptionalBoolean(request, "isOnline");
        string? action = OptionalText(request, "action", 24)?.ToUpperInvariant();
        string? status = OptionalText(request, "status", 24)?.ToUpperInvariant();
        if (action is not null)
            MergePower(ref desiredPower, action);
        if (status == "OFFLINE")
        {
            if (desiredOnline == true)
                throw new DomainRequestException("Conflicting online state.");
            desiredOnline = false;
        }
        else if (status is not null)
        {
            if (desiredOnline == false)
                throw new DomainRequestException("Conflicting online state.");
            MergePower(ref desiredPower, status);
        }

        if (desiredPower is null)
            throw new DomainRequestException("A device power state is required.");

        bool control = type == "DEVICE_CONTROL";
        if (control && desiredOnline == false)
            throw new DomainRequestException("Power commands cannot change device connectivity.");

        await using var connection = await OpenAsync(token).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token)
            .ConfigureAwait(false);
        if (control)
            await AcquireDatabaseLockAsync(connection, transaction, $"SmartHome.Lighting.{userId}", token).ConfigureAwait(false);

        using var read = new SqlCommand($"""
            SELECT D.RoomID, R.RoomName, D.DeviceName, D.IsOn, D.IsOnline,
                CASE WHEN LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType, '-', ' '), '_', ' ')))) IN {LightTypes}
                    THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END
            FROM dbo.Devices D WITH (UPDLOCK, HOLDLOCK)
            JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID
                AND (@RoomID IS NULL OR R.RoomID = @RoomID)
            """, connection, transaction);
        Add(read, "@UserID", SqlDbType.Int, userId);
        Add(read, "@DeviceID", SqlDbType.Int, deviceId);
        Add(read, "@RoomID", SqlDbType.Int, roomId);

        int ownedRoomId;
        string roomName, deviceName;
        bool isOn, online, lighting;
        await using (var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
                throw new DomainRequestException("Device is unavailable for this account or room.");
            ownedRoomId = reader.GetInt32(0);
            roomName = reader.GetString(1);
            deviceName = reader.GetString(2);
            isOn = reader.GetBoolean(3);
            online = reader.GetBoolean(4);
            lighting = reader.GetBoolean(5);
        }

        bool changed = control && isOn != desiredPower.Value;
        if (control)
        {
            if (!online)
                throw new DomainRequestException("Device is offline.");
            if (changed)
            {
                await SetDevicePowerAsync(connection, transaction, userId, deviceId, ownedRoomId,
                    lighting, desiredPower.Value, token).ConfigureAwait(false);
                isOn = desiredPower.Value;
            }
        }
        else if (isOn != desiredPower.Value || (desiredOnline.HasValue && desiredOnline.Value != online))
        {
            throw new DomainRequestException("Device update does not match the current saved state.");
        }

        bool notificationSaved = changed &&
            await AddNotificationAsync(connection, transaction, userId, "Device",
                isOn ? "Device Turned On" : "Device Turned Off", $"{deviceName} was turned {(isOn ? "ON" : "OFF")}.", token)
                .ConfigureAwait(false);
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new DomainResult(control ? changed ? "Device power updated." : "Device power already matched."
            : "Saved device state verified.", new
        {
            type = "DEVICE_UPDATE", requestId, success = true, deviceId, roomId = ownedRoomId, roomName, deviceName,
            isOn, isOnline = online, action = isOn ? "TURN_ON" : "TURN_OFF",
            status = online ? isOn ? "ON" : "OFF" : "OFFLINE",
            message = $"{deviceName} is now {(online ? isOn ? "ON" : "OFF" : "OFFLINE")}.",
            timestamp = DateTimeOffset.UtcNow, persistedToDatabase = true, persistedToNotifications = notificationSaved
        });
    }

    private static async Task SetDevicePowerAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, int deviceId, int roomId, bool lighting, bool on, CancellationToken token)
    {
        // Keep device and aggregate lighting history in the same transaction as the power change.
        using var command = new SqlCommand($"""
            UPDATE D SET IsOn = @On
            FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID AND D.IsOnline = 1 AND D.IsOn <> @On;
            IF @@ROWCOUNT <> 1 THROW 50001, 'Device state changed during processing.', 1;
            IF @Lighting = 1
            BEGIN
                INSERT dbo.LightingHistory(RoomID,DeviceID,Brightness,ActionType,PreviousValue,NewValue)
                SELECT D.RoomID,D.DeviceID,IIF(@On=1,L.Level,0),'Power',
                    CONCAT(IIF(@On=1,'Off','On'),' / ',IIF(@On=1,0,L.Level),'% / ',L.Color),
                    CONCAT(IIF(@On=1,'On','Off'),' / ',IIF(@On=1,L.Level,0),'% / ',L.Color)
                FROM dbo.Devices D
                LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID=D.DeviceID
                LEFT JOIN dbo.LightingSettings F ON F.RoomID=D.RoomID
                CROSS APPLY (SELECT COALESCE(S.Brightness,NULLIF(F.Brightness,0),75),
                    COALESCE(S.LightColor,F.LightColor,'#7B48F6')) L(Level,Color)
                WHERE D.DeviceID=@DeviceID;

                INSERT dbo.LightingHistory(RoomID,Brightness,ActionType)
                SELECT @RoomID,CAST(ROUND(AVG(CAST(IIF(D.IsOn=1 AND D.IsOnline=1,
                    COALESCE(S.Brightness,NULLIF(F.Brightness,0),75),0) AS decimal(9,2))),0) AS tinyint),'RoomBrightness'
                FROM dbo.Devices D
                LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID=D.DeviceID
                LEFT JOIN dbo.LightingSettings F ON F.RoomID=D.RoomID
                WHERE D.RoomID=@RoomID AND LOWER(LTRIM(RTRIM(REPLACE(REPLACE(D.DeviceType,'-',' '),'_',' ')))) IN {LightTypes};
            END;
            """, connection, transaction);
        Add(command, "@UserID", SqlDbType.Int, userId);
        Add(command, "@DeviceID", SqlDbType.Int, deviceId);
        Add(command, "@RoomID", SqlDbType.Int, roomId);
        Add(command, "@Lighting", SqlDbType.Bit, lighting);
        Add(command, "@On", SqlDbType.Bit, on);
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    private async Task<DomainResult> SecurityAsync(int userId, string requestId, JsonElement request,
        CancellationToken token)
    {
        if (OptionalBoolean(request, "transition") == true)
            return await ApplySecurityTransitionAsync(userId, requestId, request, token).ConfigureAwait(false);

        int? zoneId = PositiveId(request, "zoneId");
        int? deviceId = PositiveId(request, "deviceId");
        string? zoneName = OptionalText(request, "zoneName", 100);
        string eventType = RequiredText(request, "eventType", 50);
        string title = RequiredText(request, "title", 150);
        string body = (OptionalText(request, "message", 250) ?? OptionalText(request, "content", 250))
            ?? throw new DomainRequestException("A security alert message is required.");
        string severity = RequiredText(request, "severity", 20).ToUpperInvariant() switch
        {
            "INFO" => "Info", "WARNING" => "Warning", "CRITICAL" => "Critical",
            _ => throw new DomainRequestException("Invalid security severity.")
        };
        string action = RequiredText(request, "action", 24).ToUpperInvariant();
        string? status = OptionalText(request, "status", 40);
        bool manual = action == "MANUAL_ALERT";
        bool compatible = action switch
        {
            "ARM" => eventType == "AlarmArmed",
            "DISARM" => eventType == "AlarmDisarmed",
            "MOTION_DETECTED" => eventType is "Motion" or "AlarmTriggered",
            "DOOR_OPENED" => eventType is "Door" or "AlarmTriggered",
            "DOOR_CLOSED" => eventType == "Door",
            "RESET_ZONE" => eventType == "Reset",
            "MANUAL_ALERT" => eventType is "SecurityAlert" or "AlarmTriggered",
            _ => false
        };
        if (!compatible || (!manual && action is not ("ARM" or "DISARM") && zoneId is null))
            throw new DomainRequestException("Unsupported security event, action, or zone.");
        string? expectedStatus = action switch
        {
            "ARM" => "Armed",
            "DISARM" => "Disarmed",
            "MOTION_DETECTED" => eventType == "AlarmTriggered" ? "Triggered" : "Motion",
            "DOOR_OPENED" when eventType == "Door" => "Open",
            "DOOR_CLOSED" => "Closed",
            "RESET_ZONE" => "Secure",
            _ => null
        };
        if (expectedStatus is not null && status is not null &&
            !string.Equals(status, expectedStatus, StringComparison.OrdinalIgnoreCase))
            throw new DomainRequestException("Security status conflicts with the action.");
        status = expectedStatus ?? status;

        await using var connection = await OpenAsync(token).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token)
            .ConfigureAwait(false);
        await AcquireDatabaseLockAsync(connection, transaction, $"SmartHome.Security.{userId}", token).ConfigureAwait(false);

        using var command = new SqlCommand("""
            SET NOCOUNT ON;
            DECLARE @OwnedZone int, @OwnedZoneName nvarchar(100);
            SELECT TOP (1) @OwnedZone=Z.ZoneID, @OwnedZoneName=R.RoomName
            FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID=Z.RoomID
            WHERE R.UserID=@UserID AND (@Zone IS NULL OR Z.ZoneID=@Zone)
                AND (@ZoneName IS NULL OR R.RoomName=@ZoneName)
                AND (@Device IS NULL OR EXISTS (
                    SELECT 1 FROM dbo.Devices D WHERE D.DeviceID=@Device AND D.RoomID=R.RoomID))
            ORDER BY Z.ZoneID;

            IF (@Zone IS NOT NULL OR @ZoneName IS NOT NULL OR @Device IS NOT NULL OR @Manual=1)
                AND @OwnedZone IS NULL RETURN;

            IF @Manual=1
            BEGIN
                IF @EventType='AlarmTriggered' AND NOT EXISTS (
                    SELECT 1 FROM dbo.SecuritySettings S
                    JOIN dbo.Rooms R ON R.UserID=S.UserID
                    JOIN dbo.SecurityZones Z ON Z.RoomID=R.RoomID
                    JOIN dbo.SecurityEvents E ON E.ZoneID=Z.ZoneID
                    WHERE S.UserID=@UserID AND S.IsArmed=1 AND E.EventType='AlarmTriggered'
                        AND E.EventTime>=S.UpdatedAt) RETURN;
                INSERT dbo.SecurityEvents(ZoneID,DeviceID,EventType,EventDescription,Severity,EventTime)
                VALUES(@OwnedZone,@Device,'SecurityAlert',@Description,@Severity,SYSDATETIME());
            END
            ELSE IF @Action IN ('ARM','DISARM')
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM dbo.SecuritySettings
                    WHERE UserID=@UserID AND IsArmed=IIF(@Action='ARM',1,0)) RETURN;
            END
            ELSE
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM dbo.SecurityEvents E
                    WHERE E.ZoneID=@OwnedZone AND (@Device IS NULL OR E.DeviceID=@Device)
                    AND E.EventType=@EventType AND E.EventTime>=DATEADD(minute,-5,SYSDATETIME())
                    AND (@EventType<>'Door' OR E.EventDescription LIKE
                        IIF(@Action='DOOR_OPENED','%opened%','%closed%'))) RETURN;
            END;

            SELECT @OwnedZone, @OwnedZoneName;
            """, connection, transaction);
        Add(command, "@UserID", SqlDbType.Int, userId);
        Add(command, "@Zone", SqlDbType.Int, zoneId);
        Add(command, "@ZoneName", SqlDbType.NVarChar, zoneName, 100);
        Add(command, "@Device", SqlDbType.Int, deviceId);
        Add(command, "@EventType", SqlDbType.NVarChar, eventType, 50);
        Add(command, "@Action", SqlDbType.NVarChar, action, 24);
        Add(command, "@Description", SqlDbType.NVarChar, body, 250);
        Add(command, "@Severity", SqlDbType.NVarChar, severity, 20);
        Add(command, "@Manual", SqlDbType.Bit, manual);
        await using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
                throw new DomainRequestException("Security target or saved state could not be verified for this account.");
            if (zoneId.HasValue || zoneName is not null || deviceId.HasValue || manual)
            {
                zoneId = reader.GetInt32(0);
                zoneName = reader.GetString(1);
            }
        }
        bool notificationSaved = manual && await AddNotificationAsync(connection, transaction, userId,
            "Security", title, body, token).ConfigureAwait(false);
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new DomainResult(manual ? "Manual security alert saved." : "Saved security state verified.", new
        {
            type = "SECURITY_ALERT", requestId, success = true, title, message = body, severity,
            eventType, action, zoneId, zoneName, deviceId, status, timestamp = DateTimeOffset.UtcNow,
            persistedToDatabase = true, persistedToNotifications = notificationSaved
        });
    }

    private async Task<DomainResult> ApplySecurityTransitionAsync(int userId, string requestId,
        JsonElement request, CancellationToken token)
    {
        string action = RequiredText(request, "action", 24).ToUpperInvariant();
        string severity = (OptionalText(request, "severity", 20) ?? "Warning").ToUpperInvariant() switch
        {
            "INFO" => "Info", "WARNING" => "Warning", "CRITICAL" => "Critical",
            _ => throw new DomainRequestException("Invalid security severity.")
        };
        await using var connection = await OpenAsync(token).ConfigureAwait(false);
        SecurityChange change;
        try
        {
            change = await SecurityTransitions.ApplyAsync(connection, userId, action, PositiveId(request, "zoneId"),
                PositiveId(request, "deviceId"), PositiveId(request, "roomId"),
                OptionalBoolean(request, "automatic") == true, OptionalText(request, "message", 250), severity, token)
                .ConfigureAwait(false);
        }
        catch (SqlException ex) when (ex.Number is 50003 or 50005)
        {
            throw new DomainRequestException(ex.Message);
        }
        string confirmation = change.Type == "SecurityAlert" && change.Changed
            ? "Manual security alert saved." : change.Message;
        return new DomainResult(confirmation, new
        {
            type = "SECURITY_EVENT", requestId, title = "Simulated security", message = change.Message,
            severity = change.Severity, eventType = change.Type, action, zoneId = change.ZoneId,
            zoneName = change.Room, deviceId = change.DeviceId, timestamp = DateTimeOffset.UtcNow,
            persistedToDatabase = change.Changed, persistedToNotifications = change.Notified
        });
    }

    private static async Task<bool> AddNotificationAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, string category, string title, string message, CancellationToken token)
    {
        using var command = new SqlCommand("""
            INSERT dbo.Notifications(UserID, Title, Message, NotificationType, IsRead, CreatedAt)
            SELECT @UserID, @Title, @Message, @Category, 0, SYSDATETIME()
            FROM dbo.UserSettings
            WHERE UserID=@UserID AND
                CASE WHEN @Category='Security' THEN SecurityAlerts ELSE DeviceNotifications END=1;
            """, connection, transaction);
        Add(command, "@UserID", SqlDbType.Int, userId);
        Add(command, "@Category", SqlDbType.NVarChar, category, 50);
        Add(command, "@Title", SqlDbType.NVarChar, title.Length > 100 ? title[..100] : title, 100);
        Add(command, "@Message", SqlDbType.NVarChar, message, 500);
        return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(token).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task AcquireDatabaseLockAsync(SqlConnection connection, SqlTransaction transaction,
        string resource, CancellationToken token)
    {
        using var command = new SqlCommand("""
            DECLARE @Result int;
            EXEC @Result=sys.sp_getapplock @Resource=@Resource, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=3000;
            IF @Result < 0 THROW 50001, 'Smart Home state is busy.', 1;
            """, connection, transaction);
        Add(command, "@Resource", SqlDbType.NVarChar, resource, 255);
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    private static void Add(SqlCommand command, string name, SqlDbType type, object? value, int size = 0) =>
        command.Parameters.Add(name, type, size).Value = value ?? DBNull.Value;

    internal static string? OptionalText(JsonElement request, string name, int max, bool trim = true)
    {
        if (!request.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } s ||
            s.Length > max || string.IsNullOrWhiteSpace(s))
            throw new DomainRequestException($"Invalid {name}.");
        return trim ? s.Trim() : s;
    }

    internal static string RequiredText(JsonElement request, string name, int max, bool trim = true) =>
        OptionalText(request, name, max, trim) ?? throw new DomainRequestException($"{name} is required.");

    private static int? PositiveId(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id > 0)
            return id;
        throw new DomainRequestException($"Invalid {name}.");
    }

    private static bool? OptionalBoolean(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetBoolean();
        throw new DomainRequestException($"Invalid {name}.");
    }

    private static void MergePower(ref bool? power, string text)
    {
        bool parsed = text switch
        {
            "ON" or "TURN_ON" => true,
            "OFF" or "TURN_OFF" => false,
            _ => throw new DomainRequestException("Invalid device power action or status.")
        };
        if (power.HasValue && power.Value != parsed)
            throw new DomainRequestException("Conflicting power state.");
        power = parsed;
    }
}

