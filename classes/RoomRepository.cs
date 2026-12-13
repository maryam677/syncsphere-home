using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal sealed record RoomSummary(int Id, string Name, string Type, int Devices, int Online,
    int PoweredOn, decimal EnergyKwh);

internal sealed record RoomDependency(string Table, int Id, string Description, bool Shared);

internal sealed record RoomDeletePreview(int UserId, int RoomId, string Name, string Type,
    IReadOnlyList<RoomDependency> Records);

internal enum RoomDeleteResult { Deleted, Unavailable, Changed, SharedDependency }

internal sealed record RemoteDeviceUpdateResult(
    int DeviceId,
    int RoomId,
    string RoomName,
    string DeviceName,
    string DeviceType,
    bool IsOn,
    bool IsOnline,
    bool Changed);

internal static class RoomRepository
{
    internal static List<RoomSummary> LoadRooms()
    {
        using var table = DatabaseHelper.ExecuteQuery("""
            SELECT R.RoomID, R.RoomName, R.RoomType, COUNT(D.DeviceID) AS Devices,
                   COUNT(CASE WHEN D.IsOnline = 1 THEN 1 END) AS Online,
                   COUNT(CASE WHEN D.IsOn = 1 THEN 1 END) AS PoweredOn,
                   COALESCE(SUM(E.Kwh), 0) AS EnergyKwh
            FROM dbo.Rooms R
            LEFT JOIN dbo.Devices D ON D.RoomID = R.RoomID
            OUTER APPLY (
                SELECT SUM(EnergyKWh) AS Kwh FROM dbo.EnergyReadings WHERE DeviceID = D.DeviceID
            ) E
            WHERE R.UserID = @UserID
            GROUP BY R.RoomID, R.RoomName, R.RoomType
            ORDER BY R.RoomName, R.RoomID;
            """, UserParameter());

        return table.AsEnumerable().Select(row => new RoomSummary(
            row.Field<int>("RoomID"), row.Field<string>("RoomName")!, row.Field<string>("RoomType")!,
            row.Field<int>("Devices"), row.Field<int>("Online"), row.Field<int>("PoweredOn"),
            row.Field<decimal>("EnergyKwh"))).ToList();
    }

    internal static bool Save(int? roomId, string name, string type)
    {
        name = name.Trim();
        type = type.Trim();
        if (name.Length is 0 or > 100 || type.Length is 0 or > 50)
            throw new ArgumentException("Enter a room name of up to 100 characters and a room type of up to 50 characters.");

        return DatabaseHelper.ExecuteNonQuery(roomId.HasValue
            ? """
              UPDATE dbo.Rooms SET RoomName = @Name, RoomType = @Type
              WHERE RoomID = @RoomID AND UserID = @UserID
                AND NOT EXISTS (SELECT 1 FROM dbo.Rooms WITH (UPDLOCK,HOLDLOCK)
                    WHERE UserID = @UserID AND RoomName = @Name AND RoomID <> @RoomID);
              """
            : """
              INSERT dbo.Rooms (RoomName, RoomType, UserID)
              SELECT @Name, @Type, @UserID WHERE NOT EXISTS (
                  SELECT 1 FROM dbo.Rooms WITH (UPDLOCK,HOLDLOCK)
                  WHERE UserID = @UserID AND RoomName = @Name);
              """,
            UserParameter(), new("@RoomID", SqlDbType.Int) { Value = (object?)roomId ?? DBNull.Value },
            new("@Name", SqlDbType.NVarChar, 100) { Value = name },
            new("@Type", SqlDbType.NVarChar, 50) { Value = type }) == 1;
    }

    internal static void SetPower(int roomId, IEnumerable<int> deviceIds, bool isOn)
    {
        var selected = deviceIds.Distinct().ToArray();
        int userId = GetUserId();
        using var connection = DatabaseConnection.GetConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        LightingRepository.ChangeAsync(connection, transaction, userId,
            new(LightingAction.Power, RoomId: roomId, On: isOn), CancellationToken.None, selected)
            .GetAwaiter().GetResult();
        using var command = new SqlCommand($"""
            UPDATE D SET IsOn = @IsOn
            FROM dbo.Devices D
            JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            JOIN OPENJSON(@Devices) WITH (DeviceID int '$') Selected ON Selected.DeviceID = D.DeviceID
            WHERE R.RoomID = @RoomID AND R.UserID = @UserID AND D.IsOnline = 1
              AND {LightingRepository.TypeSql} NOT IN {LightingRepository.LightTypes};
            """, connection, transaction);
        command.Parameters.AddRange(new SqlParameter[]
        {
            IntParameter("@UserID", userId), IntParameter("@RoomID", roomId),
            new("@Devices", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(selected) },
            new("@IsOn", SqlDbType.Bit) { Value = isOn }
        });
        command.ExecuteNonQuery();
        if (UserSession.UserID != userId)
            throw new InvalidOperationException("The signed-in account changed.");
        transaction.Commit();
    }

    internal static RemoteDeviceUpdateResult? ApplyRemoteDeviceUpdate(
        int userId,
        int deviceId,
        bool? isOn,
        bool? isOnline)
    {
        if (userId <= 0 || deviceId <= 0)
            return null;

        using var connection = DatabaseConnection.GetConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

        int roomId;
        string roomName;
        string deviceName;
        string deviceType;
        bool currentIsOn;
        bool currentIsOnline;

        using (var selectCmd = new SqlCommand("""
            SELECT D.RoomID, R.RoomName, D.DeviceName, D.DeviceType, D.IsOn, D.IsOnline
            FROM dbo.Devices D WITH (UPDLOCK, HOLDLOCK)
            JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
            """, connection, transaction))
        {
            selectCmd.Parameters.Add(IntParameter("@DeviceID", deviceId));
            selectCmd.Parameters.Add(IntParameter("@UserID", userId));

            using var reader = selectCmd.ExecuteReader();
            if (!reader.Read())
                return null;

            roomId = reader.GetInt32(0);
            roomName = reader.GetString(1);
            deviceName = reader.GetString(2);
            deviceType = reader.GetString(3);
            currentIsOn = reader.GetBoolean(4);
            currentIsOnline = reader.GetBoolean(5);
        }

        bool nextIsOnline = isOnline ?? currentIsOnline;
        bool nextIsOn = isOn ?? currentIsOn;
        bool changed = nextIsOn != currentIsOn || nextIsOnline != currentIsOnline;

        if (changed)
        {
            if (isOnline.HasValue && nextIsOnline != currentIsOnline)
            {
                using var onlineCmd = new SqlCommand("""
                    UPDATE D SET D.IsOnline = @IsOnline
                    FROM dbo.Devices D
                    JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                    WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
                    """, connection, transaction);
                onlineCmd.Parameters.Add(IntParameter("@DeviceID", deviceId));
                onlineCmd.Parameters.Add(IntParameter("@UserID", userId));
                onlineCmd.Parameters.Add(new SqlParameter("@IsOnline", SqlDbType.Bit) { Value = nextIsOnline });
                onlineCmd.ExecuteNonQuery();
            }

            if (isOn.HasValue && nextIsOn != currentIsOn)
            {
                bool updatedViaLighting = false;
                if (LightingRepository.IsLightingType(deviceType) && nextIsOnline)
                {
                    bool hasLightingTable;
                    using (var tableCheckCmd = new SqlCommand(
                        "SELECT CASE WHEN OBJECT_ID(N'dbo.DeviceLightingSettings', N'U') IS NOT NULL THEN 1 ELSE 0 END;",
                        connection, transaction))
                    {
                        hasLightingTable = Convert.ToInt32(tableCheckCmd.ExecuteScalar() ?? 0) == 1;
                    }

                    if (hasLightingTable)
                    {
                        LightingRepository.ChangeAsync(
                            connection,
                            transaction,
                            userId,
                            new(LightingAction.Power, DeviceId: deviceId, RoomId: roomId, On: nextIsOn),
                            CancellationToken.None).GetAwaiter().GetResult();
                        updatedViaLighting = true;
                    }
                }

                if (!updatedViaLighting)
                {
                    using var powerCmd = new SqlCommand("""
                        UPDATE D SET D.IsOn = @IsOn
                        FROM dbo.Devices D
                        JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                        WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
                        """, connection, transaction);
                    powerCmd.Parameters.Add(IntParameter("@DeviceID", deviceId));
                    powerCmd.Parameters.Add(IntParameter("@UserID", userId));
                    powerCmd.Parameters.Add(new SqlParameter("@IsOn", SqlDbType.Bit) { Value = nextIsOn });
                    powerCmd.ExecuteNonQuery();
                }
            }
        }

        if (UserSession.UserID != userId)
            return null;

        transaction.Commit();
        return new RemoteDeviceUpdateResult(
            deviceId,
            roomId,
            roomName,
            deviceName,
            deviceType,
            nextIsOn,
            nextIsOnline,
            changed);
    }

    private const string PreviewSql = """
        SELECT RoomName, RoomType FROM dbo.Rooms WHERE RoomID = @RoomID AND UserID = @UserID;

        WITH OwnedRoom AS (
            SELECT RoomID FROM dbo.Rooms WHERE RoomID = @RoomID AND UserID = @UserID
        ), RoomDevices AS (
            SELECT D.* FROM dbo.Devices D JOIN OwnedRoom R ON R.RoomID = D.RoomID
        ), RoomZones AS (
            SELECT Z.* FROM dbo.SecurityZones Z JOIN OwnedRoom R ON R.RoomID = Z.RoomID
        )
        SELECT 'Devices' AS Kind, D.DeviceID AS RecordID,
               CONCAT(D.DeviceName, ' (', D.DeviceType, ')') AS Description, 0 AS Shared
        FROM RoomDevices D
        UNION ALL
        SELECT 'Energy readings', E.ReadingID,
               CONCAT('Device #', E.DeviceID, ' | ', CONVERT(nvarchar(33), E.ReadingTime, 126), ' | ', E.EnergyKWh, ' kWh'), 0
        FROM dbo.EnergyReadings E JOIN RoomDevices D ON D.DeviceID = E.DeviceID
        UNION ALL
        SELECT 'Climate readings', C.ReadingID,
               CONCAT(CONVERT(nvarchar(33), C.ReadingTime, 126), ' | Temperature ', C.Temperature,
                      ' C | Humidity ', C.Humidity, '% | Air quality ', C.AirQuality,
                      CASE WHEN C.IsSimulated = 1 THEN ' | Simulated' ELSE '' END), 0
        FROM dbo.ClimateReadings C JOIN OwnedRoom R ON R.RoomID = C.RoomID
        UNION ALL
        SELECT 'Routine actions', A.ActionID,
               CONCAT(R.RoutineName, ' (routine #', R.RoutineID, ') | ', A.ActionType, ' | Device #', A.DeviceID),
               CASE WHEN R.UserID <> @UserID THEN 1 ELSE 0 END
        FROM dbo.RoutineActions A JOIN RoomDevices D ON D.DeviceID = A.DeviceID
        JOIN dbo.Routines R ON R.RoutineID = A.RoutineID
        UNION ALL
        SELECT 'Automation rules', A.RuleID, CONCAT(A.RuleName, ' | Device #', A.DeviceID),
               CASE WHEN A.UserID <> @UserID THEN 1 ELSE 0 END
        FROM dbo.AutomationRules A JOIN RoomDevices D ON D.DeviceID = A.DeviceID
        UNION ALL
        SELECT 'Security events', E.EventID,
               CONCAT(E.EventType, ' | Zone #', E.ZoneID, ' | Device #', COALESCE(CONVERT(varchar(12), E.DeviceID), 'none'),
                      ' | ', CONVERT(nvarchar(33), E.EventTime, 126)),
               CASE WHEN RoomZone.ZoneID IS NULL OR (E.DeviceID IS NOT NULL AND RoomDevice.DeviceID IS NULL)
                    THEN 1 ELSE 0 END
        FROM dbo.SecurityEvents E
        LEFT JOIN RoomZones RoomZone ON RoomZone.ZoneID = E.ZoneID
        LEFT JOIN RoomDevices RoomDevice ON RoomDevice.DeviceID = E.DeviceID
        WHERE RoomZone.ZoneID IS NOT NULL OR RoomDevice.DeviceID IS NOT NULL
        UNION ALL
        SELECT 'Security zones', Z.ZoneID, COALESCE(Z.Description, 'Security zone'), 0 FROM RoomZones Z
        UNION ALL
        SELECT 'Lighting settings', L.RoomID, CONCAT('Brightness ', L.Brightness, '% | ', L.LightColor), 0
        FROM dbo.LightingSettings L JOIN OwnedRoom R ON R.RoomID = L.RoomID
        UNION ALL
        SELECT 'Lighting history', L.HistoryID,
               CONCAT(CONVERT(nvarchar(33), L.RecordedAt, 126), ' | Brightness ', L.Brightness, '%'), 0
        FROM dbo.LightingHistory L JOIN OwnedRoom R ON R.RoomID = L.RoomID
        ORDER BY Kind, RecordID;

        -- Older installations may not yet have applied the Lighting migration.
        -- Its existing FK deletes these settings with the device.
        IF OBJECT_ID(N'dbo.DeviceLightingSettings', N'U') IS NOT NULL
        BEGIN
            SELECT 'Device lighting settings', S.DeviceID,
                   CONCAT(D.DeviceName, ' | Brightness ', S.Brightness, '% | ', S.LightColor,
                          ' | Favorite ', S.IsFavorite, ' | Updated ', CONVERT(nvarchar(33), S.UpdatedAt, 126)), 0
            FROM dbo.DeviceLightingSettings S
            JOIN dbo.Devices D ON D.DeviceID = S.DeviceID
            JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE R.RoomID = @RoomID AND R.UserID = @UserID
            ORDER BY S.DeviceID;
        END;
        """;

    internal static RoomDeletePreview? PreviewDelete(int roomId)
    {
        int userId = GetUserId();
        using var connection = DatabaseConnection.GetConnection();
        using var command = new SqlCommand(PreviewSql, connection);
        command.Parameters.Add(IntParameter("@UserID", userId));
        command.Parameters.Add(IntParameter("@RoomID", roomId));
        connection.Open();
        return ReadPreview(command, userId, roomId);
    }

    internal static RoomDeleteResult Delete(RoomDeletePreview confirmed)
    {
        int userId = GetUserId();
        if (userId != confirmed.UserId)
            return RoomDeleteResult.Unavailable;

        using var connection = DatabaseConnection.GetConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        using var command = new SqlCommand(PreviewSql, connection, transaction);
        command.Parameters.Add(IntParameter("@UserID", userId));
        command.Parameters.Add(IntParameter("@RoomID", confirmed.RoomId));
        var current = ReadPreview(command, userId, confirmed.RoomId);
        if (current is null)
            return RoomDeleteResult.Unavailable;
        if (current.Records.Any(row => row.Shared))
            return RoomDeleteResult.SharedDependency;
        if (current.Name != confirmed.Name || current.Type != confirmed.Type ||
            !current.Records.SequenceEqual(confirmed.Records))
            return RoomDeleteResult.Changed;

        // The serializable preview holds the relevant keys and ranges until commit.
        command.CommandText = """
            SET XACT_ABORT ON;

            DELETE E FROM dbo.SecurityEvents E
            JOIN dbo.SecurityZones Z ON Z.ZoneID = E.ZoneID
            WHERE Z.RoomID = @RoomID;
            DELETE E FROM dbo.EnergyReadings E
            JOIN dbo.Devices D ON D.DeviceID = E.DeviceID WHERE D.RoomID = @RoomID;
            DELETE A FROM dbo.RoutineActions A
            JOIN dbo.Routines R ON R.RoutineID = A.RoutineID
            JOIN dbo.Devices D ON D.DeviceID = A.DeviceID
            WHERE D.RoomID = @RoomID AND R.UserID = @UserID;
            DELETE A FROM dbo.AutomationRules A
            JOIN dbo.Devices D ON D.DeviceID = A.DeviceID
            WHERE D.RoomID = @RoomID AND A.UserID = @UserID;
            DELETE FROM dbo.Devices WHERE RoomID = @RoomID;
            DELETE FROM dbo.SecurityZones WHERE RoomID = @RoomID;
            DELETE FROM dbo.LightingHistory WHERE RoomID = @RoomID;
            DELETE FROM dbo.LightingSettings WHERE RoomID = @RoomID;
            DELETE C FROM dbo.ClimateReadings C
            JOIN dbo.Rooms R ON R.RoomID = C.RoomID
            WHERE R.RoomID = @RoomID AND R.UserID = @UserID;
            DELETE FROM dbo.Rooms WHERE RoomID = @RoomID AND UserID = @UserID;
            IF @@ROWCOUNT <> 1
                THROW 50002, 'The room could not be deleted.', 1;
            """;
        command.ExecuteNonQuery();
        if (UserSession.UserID != userId)
            return RoomDeleteResult.Unavailable;
        transaction.Commit();
        return RoomDeleteResult.Deleted;
    }

    private static RoomDeletePreview? ReadPreview(SqlCommand command, int userId, int roomId)
    {
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        string name = reader.GetString(0);
        string type = reader.GetString(1);
        var records = new List<RoomDependency>();
        while (reader.NextResult())
        {
            while (reader.Read())
                records.Add(new RoomDependency(reader.GetString(0), reader.GetInt32(1),
                    reader.GetString(2), reader.GetInt32(3) != 0));
        }
        return new RoomDeletePreview(userId, roomId, name, type, records.AsReadOnly());
    }

    private static int GetUserId() => UserSession.IsLoggedIn
        ? UserSession.UserID
        : throw new InvalidOperationException("Sign in to manage rooms.");

    private static SqlParameter UserParameter() => IntParameter("@UserID", GetUserId());
    private static SqlParameter IntParameter(string name, int value) =>
        new(name, SqlDbType.Int) { Value = value };
}
