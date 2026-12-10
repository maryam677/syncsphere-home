using System.Data;
using Microsoft.Data.SqlClient;
using WinFormsApp2.SmartHomeSecurity;

namespace WinFormsApp2.classes;

internal sealed record SecurityAlarm(AlarmState State, bool AutoSimulate, bool Acknowledged);
internal sealed record SecurityZone(int Id, string Name, string Description, bool IsSecure,
    string Door, DateTime? DoorTime, bool DoorSimulated, DateTime? MotionTime, bool MotionSimulated);
internal sealed record SecurityDevice(int Id, int RoomId, int? ZoneId, string Name, string Room,
    string Capability, bool IsOn, bool IsOnline, string? Observation)
{
    internal bool Available => IsOn && IsOnline;
}
internal sealed record SecurityCamera(int Id, int? ZoneId, string Name, string Room, bool IsOn, bool IsOnline);
internal sealed record SecurityHistory(int Id, DateTime Time, string Zone, string Type, string Description,
    string Severity, bool Simulated, bool FromNetwork = false, string? Device = null);
internal sealed record SecurityHealth(decimal Integrity, decimal Reserve, int Signal, bool Firewall, DateTime Time);
internal sealed record SecurityDiagnostic(SecurityHealth Health, bool Created);
internal sealed record SecuritySnapshot(SecurityAlarm Alarm, List<SecurityZone> Zones, List<SecurityCamera> Cameras,
    List<SecurityDevice> Devices, List<SecurityHistory> History, int EventCount, int TodayEvents, int TodayAlerts, SecurityHealth? Health);

internal sealed class SqlSecurityRepository
{
    internal const string SimulationPrefix = "[Simulated] ";
    internal const string NetworkPrefix = "[Network] ";
    private const string LatestHealth = """
        SELECT TOP (1) SystemIntegrity, PowerReserve, NetworkStrength, IsFirewallActive, ReadingTime
        FROM dbo.SecurityHealthReadings WHERE UserID = @UserID ORDER BY ReadingTime DESC, ReadingID DESC
        """;

    private const string OwnedEvents = """
        WITH OwnedEvents AS (
            SELECT E.*, R.RoomName, D.DeviceName
            FROM dbo.SecurityEvents E
            JOIN dbo.SecurityZones Z ON Z.ZoneID = E.ZoneID
            JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            LEFT JOIN dbo.Devices D ON D.DeviceID = E.DeviceID
            LEFT JOIN dbo.Rooms DR ON DR.RoomID = D.RoomID
            WHERE R.UserID = @UserID AND (E.DeviceID IS NULL OR DR.UserID = @UserID)
        )
        """;

    private const string AlarmSql = OwnedEvents + """
        SELECT S.IsArmed, S.AutoSimulateEvents,
            CAST(CASE WHEN T.EventType='AlarmTriggered' THEN 1 ELSE 0 END AS bit) AS Triggered,
            CAST(CASE WHEN T.EventType='AlarmTriggered' AND EXISTS(
                SELECT 1 FROM OwnedEvents A WHERE A.EventType='AlarmAcknowledged' AND A.EventID>T.EventID)
                THEN 1 ELSE 0 END AS bit) AS Acknowledged
        FROM dbo.SecuritySettings S
        OUTER APPLY (SELECT TOP(1) EventType,EventID FROM OwnedEvents
            WHERE EventTime>=S.UpdatedAt AND EventType IN ('AlarmTriggered','AlarmCleared')
            ORDER BY EventTime DESC,EventID DESC) T
        WHERE S.UserID=@UserID;
        """;

    private const string ZonesSql = OwnedEvents + """
            SELECT Z.ZoneID, R.RoomName, Z.Description, Z.IsSecure,
                Door.EventDescription AS DoorText, Door.EventTime AS DoorTime, Door.EventType AS DoorType,
                Motion.EventDescription AS MotionText, Motion.EventTime AS MotionTime, Motion.EventType AS MotionType
            FROM dbo.SecurityZones Z
            JOIN dbo.Rooms R ON R.RoomID = Z.RoomID
            OUTER APPLY (
                SELECT TOP(1) E.EventTime, E.EventID FROM OwnedEvents E
                WHERE E.ZoneID=Z.ZoneID AND E.EventType='Reset' ORDER BY E.EventTime DESC,E.EventID DESC
            ) LastReset
            OUTER APPLY (
                SELECT TOP(1) Latest.EventDescription, Latest.EventTime, Latest.EventType
                FROM dbo.Devices D
                CROSS APPLY (
                    SELECT TOP(1) E.EventDescription,E.EventTime,E.EventType,E.EventID FROM OwnedEvents E
                    WHERE E.ZoneID=Z.ZoneID AND E.DeviceID=D.DeviceID AND E.EventType='Door'
                    ORDER BY E.EventTime DESC,E.EventID DESC
                ) Latest
                WHERE D.RoomID=R.RoomID AND D.IsOn=1 AND D.IsOnline=1
                    AND (LastReset.EventID IS NULL OR Latest.EventTime>LastReset.EventTime
                        OR Latest.EventTime=LastReset.EventTime AND Latest.EventID>LastReset.EventID)
                ORDER BY CASE WHEN Latest.EventDescription LIKE '%opened%' THEN 0 ELSE 1 END,
                    Latest.EventTime DESC,Latest.EventID DESC
            ) Door
            OUTER APPLY (
                SELECT TOP (1) E.EventDescription, E.EventTime, E.EventType
                FROM OwnedEvents E WHERE E.ZoneID = Z.ZoneID AND (E.EventType='Reset' OR (E.EventType='Motion' AND EXISTS (SELECT 1 FROM dbo.Devices D WHERE D.DeviceID=E.DeviceID AND D.RoomID=R.RoomID AND D.IsOn=1 AND D.IsOnline=1)))
                ORDER BY E.EventTime DESC, E.EventID DESC
            ) Motion
            WHERE R.UserID = @UserID
            ORDER BY R.RoomName, Z.ZoneID;
            """;

    private const string DevicesSql = $"""
        SELECT D.DeviceID,R.RoomID,Z.ZoneID,D.DeviceName,R.RoomName,D.IsOn,D.IsOnline,C.Capability,L.EventDescription
        FROM dbo.Devices D JOIN dbo.Rooms R ON R.RoomID=D.RoomID
        LEFT JOIN dbo.SecurityZones Z ON Z.RoomID=R.RoomID
        CROSS APPLY (VALUES ({SecurityTransitions.Capabilities})) C(Capability)
        OUTER APPLY (SELECT TOP(1) EventDescription FROM dbo.SecurityEvents E
            WHERE E.DeviceID=D.DeviceID AND E.ZoneID=Z.ZoneID AND E.EventType='Lock'
            ORDER BY E.EventTime DESC,E.EventID DESC) L
        WHERE R.UserID=@UserID AND C.Capability IS NOT NULL
        ORDER BY R.RoomName,D.DeviceName,D.DeviceID;
        """;

    private const string EventsSql = OwnedEvents + """
            SELECT TOP (200) EventID, EventTime, RoomName, EventType, EventDescription, Severity, DeviceName,
                COUNT(*) OVER () AS Total,
                COUNT(CASE WHEN CAST(EventTime AS date) = CAST(SYSDATETIME() AS date) THEN 1 END) OVER () AS Today,
                COUNT(CASE WHEN CAST(EventTime AS date) = CAST(SYSDATETIME() AS date)
                    AND Severity IN ('Warning', 'Critical') THEN 1 END) OVER () AS Alerts
            FROM OwnedEvents ORDER BY EventTime DESC, EventID DESC;
            """;

    internal async Task<SecuritySnapshot> LoadForUserAsync(int userId, bool includeDetails = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var alarmRows = await QueryAsync(userId, AlarmSql, cancellationToken).ConfigureAwait(false);
        var alarm = ParseAlarm(alarmRows);

        using var zoneRows = await QueryAsync(userId, ZonesSql, cancellationToken).ConfigureAwait(false);
        var zones = ParseZones(zoneRows);

        using var deviceRows = await QueryAsync(userId, DevicesSql, cancellationToken).ConfigureAwait(false);
        var devices = deviceRows.AsEnumerable().Select(row => new SecurityDevice(
            row.Field<int>("DeviceID"), row.Field<int>("RoomID"), row.Field<int?>("ZoneID"),
            row.Field<string>("DeviceName")!, row.Field<string>("RoomName")!, row.Field<string>("Capability")!,
            row.Field<bool>("IsOn"), row.Field<bool>("IsOnline"),
            row.Field<string>("EventDescription") is { } text ? Description(text) : null)).ToList();
        var cameras = devices.Where(d => d.Capability == "Camera")
            .Select(d => new SecurityCamera(d.Id, d.ZoneId, d.Name, d.Room, d.IsOn, d.IsOnline)).ToList();

        if (!includeDetails)
            return new SecuritySnapshot(alarm, zones, cameras, devices, [], 0, 0, 0, null);

        using var events = await QueryAsync(userId, EventsSql, cancellationToken).ConfigureAwait(false);
        var history = ParseHistory(events);

        using var healthRows = await QueryAsync(userId, LatestHealth, cancellationToken).ConfigureAwait(false);
        var health = ParseHealth(healthRows);

        var totals = events.AsEnumerable().FirstOrDefault();
        return new SecuritySnapshot(alarm, zones, cameras, devices, history, totals?.Field<int>("Total") ?? 0,
            totals?.Field<int>("Today") ?? 0, totals?.Field<int>("Alerts") ?? 0, health);
    }

    private static SecurityAlarm ParseAlarm(DataTable alarmRows)
    {
        var row = alarmRows.AsEnumerable().FirstOrDefault();
        return new SecurityAlarm(
            row?.Field<bool>("IsArmed") != true ? AlarmState.Disarmed :
                row.Field<bool>("Triggered") ? AlarmState.Triggered : AlarmState.Armed,
            row?.Field<bool>("AutoSimulateEvents") == true, row?.Field<bool>("Acknowledged") == true);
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
                reset ? "Unknown" : DoorState(doorText), reset ? null : z.Field<DateTime?>("DoorTime"),
                IsSimulated(doorText), z.Field<string>("MotionType") == "Motion" &&
                Description(motionText).Equals("Motion detected", StringComparison.OrdinalIgnoreCase)
                    ? z.Field<DateTime?>("MotionTime") : null, IsSimulated(motionText));
        }).ToList();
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
                IsSimulated(description), IsNetwork(description), item.Field<string>("DeviceName"));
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

    private static Task<DataTable> QueryAsync(int userId, string sql, CancellationToken cancellationToken) =>
        DatabaseHelper.ExecuteQueryAsync(sql, cancellationToken, Int("@UserID", userId));

    private static int CurrentUser() => UserSession.IsLoggedIn
        ? UserSession.UserID : throw new InvalidOperationException("Sign in to view or change security settings.");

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
        if (description.Contains("closed", StringComparison.OrdinalIgnoreCase)) return "Closed";
        return description.Contains("open", StringComparison.OrdinalIgnoreCase) ? "Open" : "Unknown";
    }
}
