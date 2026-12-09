using System.Data;
using Microsoft.Data.SqlClient;
using WinFormsApp2.SmartHomeSecurity;

namespace WinFormsApp2.classes;

internal sealed record SecurityAlarm(AlarmState State, bool AutoSimulate);
internal sealed record SecurityZone(int Id, string Name, string Description, bool IsSecure,
    string Door, DateTime? DoorTime, bool DoorSimulated, DateTime? MotionTime, bool MotionSimulated);
internal sealed record SecurityCamera(int Id, int? ZoneId, string Name, string Room, bool IsOn, bool IsOnline);
internal sealed record SecurityHistory(int Id, DateTime Time, string Zone, string Type, string Description,
    string Severity, bool Simulated, bool FromNetwork = false);
internal sealed record SecurityHealth(decimal Integrity, decimal Reserve, int Signal, bool Firewall, DateTime Time);
internal sealed record SecurityDiagnostic(SecurityHealth Health, bool Created);
internal sealed record SecuritySnapshot(SecurityAlarm Alarm, List<SecurityZone> Zones, List<SecurityCamera> Cameras,
    List<SecurityHistory> History, int EventCount, int TodayEvents, int TodayAlerts, SecurityHealth? Health);

internal sealed class SqlSecurityRepository
{
    internal const string SimulationPrefix = "[Simulated] ";
    internal const string NetworkPrefix = "[Network] ";
    private const string CameraPredicate = """
        (LOWER(LTRIM(RTRIM(D.DeviceType))) IN ('camera', 'security camera', 'smart camera')
         OR (LOWER(LTRIM(RTRIM(D.DeviceType))) = 'security' AND LOWER(D.DeviceName) LIKE '%camera%'))
        """;

    private const string LatestHealth = """
        SELECT TOP (1) SystemIntegrity, PowerReserve, NetworkStrength, IsFirewallActive, ReadingTime
        FROM dbo.SecurityHealthReadings WHERE UserID = @UserID ORDER BY ReadingTime DESC, ReadingID DESC
        """;

    private const string OwnedEvents = """
        WITH OwnedEvents AS (
            SELECT E.*, R.RoomName
            FROM dbo.SecurityEvents E
            JOIN dbo.SecurityZones Z ON Z.ZoneID = E.ZoneID
            JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            LEFT JOIN dbo.Devices D ON D.DeviceID = E.DeviceID
            LEFT JOIN dbo.Rooms DR ON DR.RoomID = D.RoomID
            WHERE R.UserID = @UserID AND (E.DeviceID IS NULL OR DR.UserID = @UserID)
        )
        """;

    private const string AlarmSql = OwnedEvents + """
            SELECT S.IsArmed, S.AutoSimulateEvents, CAST(CASE WHEN EXISTS (
                SELECT 1 FROM OwnedEvents E WHERE E.EventType = 'AlarmTriggered' AND E.EventTime >= S.UpdatedAt
            ) THEN 1 ELSE 0 END AS bit) AS Triggered
            FROM dbo.SecuritySettings S WHERE S.UserID = @UserID;
            """;

    private const string ZonesSql = OwnedEvents + """
            SELECT Z.ZoneID, R.RoomName, Z.Description, Z.IsSecure,
                Door.EventDescription AS DoorText, Door.EventTime AS DoorTime, Door.EventType AS DoorType,
                Motion.EventDescription AS MotionText, Motion.EventTime AS MotionTime, Motion.EventType AS MotionType
            FROM dbo.SecurityZones Z
            JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            OUTER APPLY (
                SELECT TOP (1) E.EventDescription, E.EventTime, E.EventType
                FROM OwnedEvents E WHERE E.ZoneID = Z.ZoneID AND E.EventType IN ('Door', 'Reset')
                ORDER BY E.EventTime DESC, E.EventID DESC
            ) Door
            OUTER APPLY (
                SELECT TOP (1) E.EventDescription, E.EventTime, E.EventType
                FROM OwnedEvents E WHERE E.ZoneID = Z.ZoneID AND E.EventType IN ('Motion', 'Reset')
                ORDER BY E.EventTime DESC, E.EventID DESC
            ) Motion
            WHERE R.UserID = @UserID
            ORDER BY R.RoomName, Z.ZoneID;
            """;

    private const string CamerasSql = $"""
            SELECT D.DeviceID, Z.ZoneID, D.DeviceName, R.RoomName, D.IsOn, D.IsOnline
            FROM dbo.Devices D
            JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            LEFT JOIN dbo.SecurityZones Z ON Z.RoomID = D.RoomID
            WHERE R.UserID = @UserID AND {CameraPredicate}
            ORDER BY R.RoomName, D.DeviceName, D.DeviceID;
            """;

    private const string EventsSql = OwnedEvents + """
            SELECT TOP (200) EventID, EventTime, RoomName, EventType, EventDescription, Severity,
                COUNT(*) OVER () AS Total,
                COUNT(CASE WHEN CAST(EventTime AS date) = CAST(SYSDATETIME() AS date) THEN 1 END) OVER () AS Today,
                COUNT(CASE WHEN CAST(EventTime AS date) = CAST(SYSDATETIME() AS date)
                    AND Severity IN ('Warning', 'Critical') THEN 1 END) OVER () AS Alerts
            FROM OwnedEvents ORDER BY EventTime DESC, EventID DESC;
            """;

    internal SecuritySnapshot Load(bool includeDetails = true) => LoadForUser(CurrentUser(), includeDetails);

    internal Task<SecuritySnapshot> LoadAsync(bool includeDetails = true, CancellationToken cancellationToken = default) =>
        LoadForUserAsync(CurrentUser(), includeDetails, cancellationToken);

    internal SecuritySnapshot LoadForUser(int userId, bool includeDetails = true)
    {
        using var alarmRows = Query(userId, AlarmSql);
        var alarm = ParseAlarm(alarmRows);

        using var zoneRows = Query(userId, ZonesSql);
        var zones = ParseZones(zoneRows);

        using var cameraRows = Query(userId, CamerasSql);
        var cameras = ParseCameras(cameraRows);

        if (!includeDetails)
            return new SecuritySnapshot(alarm, zones, cameras, [], 0, 0, 0, null);

        using var events = Query(userId, EventsSql);
        var history = ParseHistory(events);

        using var healthRows = Query(userId, LatestHealth);
        var health = ParseHealth(healthRows);

        var totals = events.AsEnumerable().FirstOrDefault();
        return new SecuritySnapshot(alarm, zones, cameras, history, totals?.Field<int>("Total") ?? 0,
            totals?.Field<int>("Today") ?? 0, totals?.Field<int>("Alerts") ?? 0, health);
    }

    internal async Task<SecuritySnapshot> LoadForUserAsync(int userId, bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var alarmRows = await QueryAsync(userId, AlarmSql, cancellationToken).ConfigureAwait(false);
        var alarm = ParseAlarm(alarmRows);

        using var zoneRows = await QueryAsync(userId, ZonesSql, cancellationToken).ConfigureAwait(false);
        var zones = ParseZones(zoneRows);

        using var cameraRows = await QueryAsync(userId, CamerasSql, cancellationToken).ConfigureAwait(false);
        var cameras = ParseCameras(cameraRows);

        if (!includeDetails)
            return new SecuritySnapshot(alarm, zones, cameras, [], 0, 0, 0, null);

        using var events = await QueryAsync(userId, EventsSql, cancellationToken).ConfigureAwait(false);
        var history = ParseHistory(events);

        using var healthRows = await QueryAsync(userId, LatestHealth, cancellationToken).ConfigureAwait(false);
        var health = ParseHealth(healthRows);

        var totals = events.AsEnumerable().FirstOrDefault();
        return new SecuritySnapshot(alarm, zones, cameras, history, totals?.Field<int>("Total") ?? 0,
            totals?.Field<int>("Today") ?? 0, totals?.Field<int>("Alerts") ?? 0, health);
    }

    private static SecurityAlarm ParseAlarm(DataTable alarmRows)
    {
        var row = alarmRows.AsEnumerable().FirstOrDefault();
        return new SecurityAlarm(
            row?.Field<bool>("IsArmed") != true ? AlarmState.Disarmed :
                row.Field<bool>("Triggered") ? AlarmState.Triggered : AlarmState.Armed,
            row?.Field<bool>("AutoSimulateEvents") == true);
    }

    private static List<SecurityZone> ParseZones(DataTable zoneRows)
    {
        return zoneRows.AsEnumerable().Select(z =>
        {
            string? doorText = z.Field<string>("DoorText");
            string? motionText = z.Field<string>("MotionText");
            bool reset = z.Field<string>("DoorType") == "Reset";
            return new SecurityZone(z.Field<int>("ZoneID"), z.Field<string>("RoomName")!,
                z.Field<string>("Description") ?? "", z.Field<bool>("IsSecure"),
                reset ? "Closed" : DoorState(doorText), z.Field<DateTime?>("DoorTime"),
                IsSimulated(doorText), z.Field<string>("MotionType") == "Motion" &&
                Description(motionText).Equals("Motion detected", StringComparison.OrdinalIgnoreCase)
                    ? z.Field<DateTime?>("MotionTime") : null, IsSimulated(motionText));
        }).ToList();
    }

    private static List<SecurityCamera> ParseCameras(DataTable cameraRows)
    {
        return cameraRows.AsEnumerable().Select(camera => new SecurityCamera(
            camera.Field<int>("DeviceID"), camera.Field<int?>("ZoneID"), camera.Field<string>("DeviceName")!,
            camera.Field<string>("RoomName")!, camera.Field<bool>("IsOn"), camera.Field<bool>("IsOnline"))).ToList();
    }

    private static List<SecurityHistory> ParseHistory(DataTable events)
    {
        return events.AsEnumerable().Select(item =>
        {
            string type = item.Field<string>("EventType")!;
            string? description = item.Field<string>("EventDescription");
            return new SecurityHistory(item.Field<int>("EventID"), item.Field<DateTime>("EventTime"),
                type is "AlarmArmed" or "AlarmDisarmed" ? "System" : item.Field<string>("RoomName")!,
                type, Description(description), item.Field<string>("Severity")!,
                IsSimulated(description), IsNetwork(description));
        }).ToList();
    }

    private static SecurityHealth? ParseHealth(DataTable healthRows)
    {
        return healthRows.AsEnumerable().Select(h => new SecurityHealth(h.Field<decimal>("SystemIntegrity"),
            h.Field<decimal>("PowerReserve"), h.Field<int>("NetworkStrength"), h.Field<bool>("IsFirewallActive"),
            h.Field<DateTime>("ReadingTime"))).FirstOrDefault();
    }

    internal async Task<SecurityDiagnostic?> RunDiagnosticsAsync(CancellationToken cancellationToken)
    {
        int userId = CurrentUser();
        using var connection = DatabaseConnection.GetConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        using var command = new SqlCommand("""
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            DECLARE @Owner int, @Created bit = 0;
            -- Serialize diagnostic requests for this user until the transaction ends.
            SELECT @Owner = UserID FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE UserID = @UserID;
            IF @Owner IS NULL THROW 50004, 'The security account is unavailable.', 1;

            DECLARE @Now datetime2 = SYSDATETIME();
            IF NOT EXISTS (
                SELECT 1 FROM dbo.SecurityHealthReadings
                WHERE UserID = @UserID AND ReadingTime BETWEEN DATEADD(second, -15, @Now) AND @Now
            )
            BEGIN
                INSERT dbo.SecurityHealthReadings
                    (UserID, SystemIntegrity, PowerReserve, NetworkStrength, IsFirewallActive, ReadingTime)
                VALUES (@UserID, @Integrity, @Reserve, @Signal, @Firewall, @Now);
                SET @Created = 1;
            END;
            """ + "\n" + LatestHealth + "; SELECT @Created;", connection, transaction);
        command.Parameters.Add(Int("@UserID", userId));
        command.Parameters.Add(new SqlParameter("@Integrity", SqlDbType.Decimal)
        {
            Precision = 5, Scale = 2, Value = Random.Shared.Next(9200, 10001) / 100m
        });
        command.Parameters.Add(new SqlParameter("@Reserve", SqlDbType.Decimal)
        {
            Precision = 5, Scale = 2, Value = Random.Shared.Next(6500, 10001) / 100m
        });
        command.Parameters.Add(Int("@Signal", Random.Shared.Next(-85, -44)));
        command.Parameters.Add(new SqlParameter("@Firewall", SqlDbType.Bit) { Value = true });

        SecurityHealth health;
        bool created;
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            health = new SecurityHealth(reader.GetDecimal(0), reader.GetDecimal(1), reader.GetInt32(2),
                reader.GetBoolean(3), reader.GetDateTime(4));
            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            created = reader.GetBoolean(0);
        }
        if (UserSession.UserID != userId)
            return null;
        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SecurityDiagnostic(health, created);
    }

    internal void SetArmed(bool armed) => Write("""
        DECLARE @Now datetime2 = SYSDATETIME();
        UPDATE dbo.SecuritySettings SET IsArmed = @Armed, UpdatedAt = @Now
        WHERE UserID = @UserID AND IsArmed <> @Armed;
        IF @@ROWCOUNT = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.SecuritySettings WHERE UserID = @UserID) RETURN;
            INSERT dbo.SecuritySettings (UserID, IsArmed, UpdatedAt) VALUES (@UserID, @Armed, @Now);
        END;
        INSERT dbo.SecurityEvents (ZoneID, EventType, EventDescription, EventTime)
        SELECT TOP (1) Z.ZoneID, CASE WHEN @Armed = 1 THEN 'AlarmArmed' ELSE 'AlarmDisarmed' END,
            CASE WHEN @Armed = 1 THEN 'Alarm armed' ELSE 'Alarm disarmed' END, @Now
        FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID = Z.RoomID WHERE R.UserID = @UserID
        ORDER BY Z.ZoneID;
        """, new SqlParameter("@Armed", SqlDbType.Bit) { Value = armed });

    internal void SetAutoSimulation(bool enabled) => Write("""
        UPDATE dbo.SecuritySettings SET AutoSimulateEvents = @Enabled WHERE UserID = @UserID;
        IF @@ROWCOUNT = 0
            INSERT dbo.SecuritySettings (UserID, AutoSimulateEvents) VALUES (@UserID, @Enabled);
        """, new SqlParameter("@Enabled", SqlDbType.Bit) { Value = enabled });

    internal void SetCameraPower(int deviceId, bool isOn) => Write($"""
        UPDATE D SET D.IsOn = @Power
        FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID = D.RoomID
        WHERE R.UserID = @UserID AND D.DeviceID = @DeviceID AND D.IsOnline = 1 AND D.IsOn <> @Power
          AND {CameraPredicate};
        IF @@ROWCOUNT = 0 RETURN;

        INSERT dbo.SecurityEvents (ZoneID, DeviceID, EventType, EventDescription)
        SELECT Z.ZoneID, D.DeviceID, 'Camera', CASE WHEN @Power = 1 THEN 'Camera turned on' ELSE 'Camera turned off' END
        FROM dbo.Devices D JOIN dbo.SecurityZones Z ON Z.RoomID = D.RoomID
        JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
        WHERE R.UserID = @UserID AND D.DeviceID = @DeviceID;
        """, Int("@DeviceID", deviceId), new("@Power", SqlDbType.Bit) { Value = isOn });

    internal void SimulateMotion(int zoneId) => Simulate(zoneId, "Motion", "Motion detected", "Warning", true, null);
    internal void SimulateDoor(int zoneId, bool opening) => Simulate(zoneId, "Door",
        opening ? "Door opened" : "Door closed", "Info", opening, !opening);
    internal void ResetZone(int zoneId) => Simulate(zoneId, "Reset", "Zone reset completed", "Info", false, true);

    internal void SimulateAutomatically(int zoneId, bool motion, bool opening)
    {
        if (motion)
            Simulate(zoneId, "Motion", "Motion detected", "Warning", true, null, automatic: true);
        else
            Simulate(zoneId, "Door", opening ? "Door opened" : "Door closed", "Info", opening, !opening, automatic: true);
    }

    private static void Simulate(int zoneId, string kind, string description, string severity,
        bool canTrigger, bool? secure, bool automatic = false) => Write("""
        IF NOT EXISTS (
            SELECT 1 FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            WHERE Z.ZoneID = @ZoneID AND R.UserID = @UserID
        ) RETURN;

        IF @Automatic = 1
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM dbo.SecuritySettings
                WHERE UserID = @UserID AND IsArmed = 1 AND AutoSimulateEvents = 1
            ) RETURN;
        """ + OwnedEvents + """
            SELECT @Automatic = CASE WHEN EXISTS (
                SELECT 1 FROM OwnedEvents E
                JOIN dbo.SecuritySettings S ON S.UserID = @UserID
                WHERE (E.EventType = 'AlarmTriggered' AND E.EventTime >= S.UpdatedAt)
                   OR (E.EventType IN ('Door', 'Motion') AND LEFT(E.EventDescription, LEN(@SimulationPrefix)) = @SimulationPrefix
                       AND E.EventTime >= DATEADD(second, -15, SYSDATETIME()))
            ) THEN 0 ELSE 1 END;
            IF @Automatic = 0 RETURN;
        END;

        IF @Kind = 'Door'
        BEGIN
            DECLARE @PreviousType nvarchar(50), @PreviousDescription nvarchar(250);
        """ + OwnedEvents + """
            SELECT TOP (1) @PreviousType = E.EventType, @PreviousDescription = E.EventDescription
            FROM OwnedEvents E WHERE E.ZoneID = @ZoneID AND E.EventType IN ('Door', 'Reset')
            ORDER BY E.EventTime DESC, E.EventID DESC;
            IF @PreviousDescription = @Description OR (@Secure = 1 AND @PreviousType = 'Reset') RETURN;
        END;

        IF @Secure IS NOT NULL
            UPDATE Z SET IsSecure = @Secure
            FROM dbo.SecurityZones Z JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            WHERE Z.ZoneID = @ZoneID AND R.UserID = @UserID;
        INSERT dbo.SecurityEvents (ZoneID, EventType, EventDescription, Severity)
        VALUES (@ZoneID, @Kind, @Description, @Severity);

        IF @CanTrigger = 1 AND EXISTS (
            SELECT 1 FROM dbo.SecuritySettings S
            WHERE S.UserID = @UserID AND S.IsArmed = 1 AND NOT EXISTS (
                SELECT 1 FROM dbo.SecurityEvents E
                JOIN dbo.SecurityZones Z ON Z.ZoneID = E.ZoneID
                JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
                LEFT JOIN dbo.Devices D ON D.DeviceID = E.DeviceID
                LEFT JOIN dbo.Rooms DR ON DR.RoomID = D.RoomID
                WHERE R.UserID = @UserID AND (E.DeviceID IS NULL OR DR.UserID = @UserID)
                  AND E.EventType = 'AlarmTriggered' AND E.EventTime >= S.UpdatedAt
            )
        )
            INSERT dbo.SecurityEvents (ZoneID, EventType, EventDescription, Severity)
            VALUES (@ZoneID, 'AlarmTriggered', @AlarmDescription, 'Critical');
        """, Int("@ZoneID", zoneId),
        new("@Kind", SqlDbType.NVarChar, 50) { Value = kind },
        new("@Description", SqlDbType.NVarChar, 250) { Value = SimulationPrefix + description },
        new("@Severity", SqlDbType.NVarChar, 20) { Value = severity },
        new("@Secure", SqlDbType.Bit) { Value = (object?)secure ?? DBNull.Value },
        new("@Automatic", SqlDbType.Bit) { Value = automatic },
        new("@SimulationPrefix", SqlDbType.NVarChar, 20) { Value = SimulationPrefix.TrimEnd() },
        new("@CanTrigger", SqlDbType.Bit) { Value = canTrigger },
        new("@AlarmDescription", SqlDbType.NVarChar, 250) { Value = SimulationPrefix + "Alarm triggered" });

    private static DataTable Query(int userId, string sql) => DatabaseHelper.ExecuteQuery(sql, Int("@UserID", userId));

    private static Task<DataTable> QueryAsync(int userId, string sql, CancellationToken cancellationToken) =>
        DatabaseHelper.ExecuteQueryAsync(sql, cancellationToken, Int("@UserID", userId));

    private static void Write(string sql, params SqlParameter[] parameters)
    {
        int userId = CurrentUser();
        using var connection = DatabaseConnection.GetConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        using var command = new SqlCommand("""
            SET XACT_ABORT ON;
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock @Resource = @Lock, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 2500;
            IF @Result < 0 THROW 50003, 'Security settings are busy. Try again.', 1;
            """ + "\n" + sql, connection, transaction);
        command.Parameters.Add(Int("@UserID", userId));
        command.Parameters.Add("@Lock", SqlDbType.NVarChar, 255).Value = $"SmartHome.Security.{userId}";
        command.Parameters.AddRange(parameters);
        command.ExecuteNonQuery();
        if (UserSession.UserID == userId)
            transaction.Commit();
    }

    private static int CurrentUser() => UserSession.IsLoggedIn
        ? UserSession.UserID : throw new InvalidOperationException("Sign in to view or change security settings.");

    internal static bool RecordNetworkAlert(
        int userId,
        string eventType,
        string description,
        string severity,
        int? zoneId,
        string? zoneName,
        int? deviceId,
        string? status)
    {
        if (userId <= 0)
            return false;

        string normalizedType = string.IsNullOrWhiteSpace(eventType) ? "SecurityAlert" : eventType.Trim();
        if (normalizedType.Length > 50)
            normalizedType = normalizedType[..50];

        string normalizedSeverity = severity?.Trim().ToLowerInvariant() switch
        {
            "critical" => "Critical",
            "info" => "Info",
            _ => "Warning"
        };

        string cleanDescription = string.IsNullOrWhiteSpace(description) ? normalizedType : description.Trim();
        string storedDescription = cleanDescription.StartsWith(NetworkPrefix, StringComparison.OrdinalIgnoreCase)
            ? cleanDescription
            : NetworkPrefix + cleanDescription;
        if (storedDescription.Length > 250)
            storedDescription = storedDescription[..250];

        string normalizedStatus = (status ?? cleanDescription).Trim().ToLowerInvariant();
        bool? zoneSecure = null;
        if (normalizedType.Equals("Reset", StringComparison.OrdinalIgnoreCase))
            zoneSecure = true;
        else if (normalizedType.Equals("Door", StringComparison.OrdinalIgnoreCase))
        {
            if (normalizedStatus.Contains("open") || normalizedStatus.Contains("unlock"))
                zoneSecure = false;
            else if (normalizedStatus.Contains("close") || normalizedStatus.Contains("lock"))
                zoneSecure = true;
        }

        bool canTriggerAlarm = normalizedType.Equals("Motion", StringComparison.OrdinalIgnoreCase) ||
            (normalizedType.Equals("Door", StringComparison.OrdinalIgnoreCase) && zoneSecure == false);

        using var connection = DatabaseConnection.GetConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        using var command = new SqlCommand("""
            SET XACT_ABORT ON;
            DECLARE @LockResult int;
            EXEC @LockResult = sys.sp_getapplock @Resource = @Lock, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 2500;
            IF @LockResult < 0 THROW 50003, 'Security settings are busy. Try again.', 1;

            DECLARE @ResolvedZoneID int = NULL;
            IF @ZoneID IS NOT NULL
            BEGIN
                SELECT TOP (1) @ResolvedZoneID = Z.ZoneID
                FROM dbo.SecurityZones Z
                JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
                WHERE Z.ZoneID = @ZoneID AND R.UserID = @UserID;
            END;

            IF @ResolvedZoneID IS NULL AND @ZoneName IS NOT NULL AND LEN(@ZoneName) > 0
            BEGIN
                SELECT TOP (1) @ResolvedZoneID = Z.ZoneID
                FROM dbo.SecurityZones Z
                JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
                WHERE R.UserID = @UserID AND LOWER(LTRIM(RTRIM(R.RoomName))) = LOWER(LTRIM(RTRIM(@ZoneName)))
                ORDER BY Z.ZoneID;
            END;

            IF @ResolvedZoneID IS NULL AND @DeviceID IS NOT NULL
            BEGIN
                SELECT TOP (1) @ResolvedZoneID = Z.ZoneID
                FROM dbo.Devices D
                JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                JOIN dbo.SecurityZones Z ON Z.RoomID = R.RoomID
                WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID
                ORDER BY Z.ZoneID;
            END;

            IF @ResolvedZoneID IS NULL
            BEGIN
                SELECT TOP (1) @ResolvedZoneID = Z.ZoneID
                FROM dbo.SecurityZones Z
                JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
                WHERE R.UserID = @UserID
                ORDER BY Z.ZoneID;
            END;

            IF @ResolvedZoneID IS NULL
            BEGIN
                SELECT 0;
                RETURN;
            END;

            DECLARE @ResolvedDeviceID int = NULL;
            IF @DeviceID IS NOT NULL
            BEGIN
                SELECT TOP (1) @ResolvedDeviceID = D.DeviceID
                FROM dbo.Devices D
                JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
            END;

            DECLARE @Now datetime2 = SYSDATETIME();

            IF @EventType = 'AlarmArmed' OR @EventType = 'AlarmDisarmed'
            BEGIN
                DECLARE @Armed bit = CASE WHEN @EventType = 'AlarmArmed' THEN 1 ELSE 0 END;
                UPDATE dbo.SecuritySettings SET IsArmed = @Armed, UpdatedAt = @Now WHERE UserID = @UserID;
                IF @@ROWCOUNT = 0
                    INSERT dbo.SecuritySettings (UserID, IsArmed, UpdatedAt) VALUES (@UserID, @Armed, @Now);
            END;

            IF @ZoneSecure IS NOT NULL
            BEGIN
                UPDATE dbo.SecurityZones SET IsSecure = @ZoneSecure WHERE ZoneID = @ResolvedZoneID;
            END;

            INSERT dbo.SecurityEvents (ZoneID, DeviceID, EventType, EventDescription, Severity, EventTime)
            VALUES (@ResolvedZoneID, @ResolvedDeviceID, @EventType, @EventDescription, @Severity, @Now);

            IF @CanTriggerAlarm = 1 AND EXISTS (
                SELECT 1 FROM dbo.SecuritySettings S
                WHERE S.UserID = @UserID AND S.IsArmed = 1 AND NOT EXISTS (
                    SELECT 1 FROM dbo.SecurityEvents E
                    JOIN dbo.SecurityZones Z ON Z.ZoneID = E.ZoneID
                    JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
                    WHERE R.UserID = @UserID AND E.EventType = 'AlarmTriggered' AND E.EventTime >= S.UpdatedAt
                )
            )
            BEGIN
                INSERT dbo.SecurityEvents (ZoneID, DeviceID, EventType, EventDescription, Severity, EventTime)
                VALUES (@ResolvedZoneID, @ResolvedDeviceID, 'AlarmTriggered', @NetworkAlarmDesc, 'Critical', @Now);
            END;

            SELECT 1;
            """, connection, transaction);

        string? trimmedZoneName = string.IsNullOrWhiteSpace(zoneName) ? null : zoneName.Trim();
        if (trimmedZoneName is { Length: > 100 })
            trimmedZoneName = trimmedZoneName[..100];

        command.Parameters.Add(Int("@UserID", userId));
        command.Parameters.Add("@Lock", SqlDbType.NVarChar, 255).Value = $"SmartHome.Security.{userId}";
        command.Parameters.Add(new SqlParameter("@ZoneID", SqlDbType.Int) { Value = (object?)zoneId ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@ZoneName", SqlDbType.NVarChar, 100) { Value = (object?)trimmedZoneName ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@DeviceID", SqlDbType.Int) { Value = (object?)deviceId ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@EventType", SqlDbType.NVarChar, 50) { Value = normalizedType });
        command.Parameters.Add(new SqlParameter("@EventDescription", SqlDbType.NVarChar, 250) { Value = storedDescription });
        command.Parameters.Add(new SqlParameter("@Severity", SqlDbType.NVarChar, 20) { Value = normalizedSeverity });
        command.Parameters.Add(new SqlParameter("@ZoneSecure", SqlDbType.Bit) { Value = (object?)zoneSecure ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@CanTriggerAlarm", SqlDbType.Bit) { Value = canTriggerAlarm });
        command.Parameters.Add(new SqlParameter("@NetworkAlarmDesc", SqlDbType.NVarChar, 250) { Value = NetworkPrefix + "Alarm triggered" });

        int inserted = Convert.ToInt32(command.ExecuteScalar() ?? 0);
        if (UserSession.UserID == userId)
            transaction.Commit();

        return inserted == 1;
    }

    private static SqlParameter Int(string name, int value) => new(name, SqlDbType.Int) { Value = value };
    private static bool IsSimulated(string? value) => value?.StartsWith(SimulationPrefix, StringComparison.OrdinalIgnoreCase) == true;
    private static bool IsNetwork(string? value) => value?.StartsWith(NetworkPrefix, StringComparison.OrdinalIgnoreCase) == true;
    private static string Description(string? value)
    {
        if (IsSimulated(value))
            return value![SimulationPrefix.Length..];
        if (IsNetwork(value))
            return value![NetworkPrefix.Length..];
        return value ?? "";
    }
    private static string DoorState(string? value)
    {
        string description = Description(value);
        if (description.Contains("unlocked", StringComparison.OrdinalIgnoreCase)) return "Unlocked";
        if (description.Contains("locked", StringComparison.OrdinalIgnoreCase)) return "Locked";
        if (description.Contains("closed", StringComparison.OrdinalIgnoreCase)) return "Closed";
        return description.Contains("open", StringComparison.OrdinalIgnoreCase) ? "Open" : "Unknown";
    }
}
