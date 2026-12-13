using System.Data;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    internal sealed record DeviceRoom(int RoomId, string Name);

    internal sealed record DeviceRecord(int DeviceId, DeviceRoom Room, string Name,
        string Type, string Connection, bool IsOn, bool IsOnline);

    internal sealed record DeviceSnapshot(List<DeviceRoom> Rooms, List<DeviceRecord> Devices);

    internal sealed record DeviceInput(int RoomId, string Name, string Type, string Connection);

    internal sealed record DeviceDependencies(long EnergyReadings, long RoutineActions,
        long AutomationRules, long SecurityEvents);

    internal enum DeviceDeleteResult { Unavailable, DependenciesChanged, Deleted }

    internal static class DeviceRepository
    {
        internal static async Task<DeviceSnapshot> LoadSnapshotAsync(int userId, CancellationToken cancellationToken)
        {
            using var connection = DatabaseConnection.GetConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT RoomID, RoomName FROM dbo.Rooms
                WHERE UserID = @UserID ORDER BY RoomName, RoomID;

                SELECT D.DeviceID, R.RoomID, R.RoomName, D.DeviceName, D.DeviceType,
                       D.ConnectionType, D.IsOn, D.IsOnline
                FROM dbo.Devices D INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE R.UserID = @UserID
                ORDER BY D.DeviceName, D.DeviceID;
                """;
            command.Parameters.Add(IntParameter("@UserID", userId));

            var rooms = new List<DeviceRoom>();
            var devices = new List<DeviceRecord>();
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                rooms.Add(new DeviceRoom(reader.GetInt32(0), reader.GetString(1)));

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                devices.Add(new DeviceRecord(reader.GetInt32(0),
                    new DeviceRoom(reader.GetInt32(1), reader.GetString(2)),
                    reader.GetString(3), reader.GetString(4), reader.GetString(5),
                    reader.GetBoolean(6), reader.GetBoolean(7)));
            }

            return new DeviceSnapshot(rooms, devices);
        }

        internal static List<DeviceRecord> LoadDevices() => LoadDevices(null);

        internal static List<DeviceRecord> LoadDevices(int? roomId)
        {
            using var rows = DatabaseHelper.ExecuteQuery("""
                SELECT D.DeviceID, D.RoomID, R.RoomName, D.DeviceName, D.DeviceType,
                       D.ConnectionType, D.IsOn, D.IsOnline
                FROM dbo.Devices D INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE R.UserID = @UserID AND (@RoomID IS NULL OR D.RoomID = @RoomID)
                ORDER BY D.DeviceName, D.DeviceID;
                """, SessionUser(), new("@RoomID", SqlDbType.Int) { Value = (object?)roomId ?? DBNull.Value });

            return rows.AsEnumerable().Select(row => new DeviceRecord(
                row.Field<int>("DeviceID"),
                new DeviceRoom(row.Field<int>("RoomID"), row.Field<string>("RoomName")!),
                row.Field<string>("DeviceName")!, row.Field<string>("DeviceType")!,
                row.Field<string>("ConnectionType")!, row.Field<bool>("IsOn"),
                row.Field<bool>("IsOnline"))).ToList();
        }

        internal static bool Save(DeviceInput input, int? deviceId)
        {
            string name = input.Name.Trim();
            string type = input.Type.Trim();
            string connection = input.Connection.Trim();
            if (input.RoomId <= 0 || name.Length is 0 or > 100 ||
                type.Length is 0 or > 50 || connection.Length is 0 or > 50)
            {
                throw new ArgumentException(
                    "Select a room and enter a device name, type, and connection. The limits are 100 characters for names and 50 for types and connections.");
            }

            SqlParameter[] parameters =
            [
                SessionUser(),
                IntParameter("@RoomID", input.RoomId),
                new("@DeviceName", SqlDbType.NVarChar, 100) { Value = name },
                new("@DeviceType", SqlDbType.NVarChar, 50) { Value = type },
                new("@ConnectionType", SqlDbType.NVarChar, 50) { Value = connection }
            ];

            if (deviceId is int id)
            {
                return DatabaseHelper.ExecuteNonQuery("""
                    UPDATE D SET RoomID = Destination.RoomID, DeviceName = @DeviceName,
                                 DeviceType = @DeviceType, ConnectionType = @ConnectionType
                    FROM dbo.Devices D
                    INNER JOIN dbo.Rooms SourceRoom ON SourceRoom.RoomID = D.RoomID
                    INNER JOIN dbo.Rooms Destination ON Destination.RoomID = @RoomID
                    WHERE D.DeviceID = @DeviceID AND SourceRoom.UserID = @UserID
                                                 AND Destination.UserID = @UserID
                      AND NOT EXISTS (SELECT 1 FROM dbo.Devices WITH (UPDLOCK,HOLDLOCK)
                          WHERE RoomID = @RoomID AND DeviceName = @DeviceName AND DeviceID <> @DeviceID);
                    """, [.. parameters, IntParameter("@DeviceID", id)]) == 1;
            }

            return DatabaseHelper.ExecuteNonQuery("""
                INSERT INTO dbo.Devices (RoomID, DeviceName, DeviceType, ConnectionType, IsOn, IsOnline)
                SELECT RoomID, @DeviceName, @DeviceType, @ConnectionType, 0, 1
                FROM dbo.Rooms WHERE RoomID = @RoomID AND UserID = @UserID
                  AND NOT EXISTS (SELECT 1 FROM dbo.Devices WITH (UPDLOCK,HOLDLOCK)
                      WHERE RoomID = @RoomID AND DeviceName = @DeviceName);
                """, parameters) == 1;
        }

        internal static bool SetPower(DeviceRecord device, bool isOn)
        {
            if (LightingRepository.IsLightingType(device.Type))
                return new LightingRepository().ChangeAsync(UserSession.UserID,
                    new(LightingAction.Power, device.DeviceId, On: isOn, ExpectedPower: device.IsOn),
                    CancellationToken.None).GetAwaiter().GetResult().Changed == 1;

            return DatabaseHelper.ExecuteNonQuery("""
                UPDATE D SET IsOn = @IsOn
                FROM dbo.Devices D INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID
                  AND D.IsOnline = 1 AND D.IsOn = @ExpectedState;
                """, SessionUser(), IntParameter("@DeviceID", device.DeviceId),
                new("@IsOn", SqlDbType.Bit) { Value = isOn },
                new("@ExpectedState", SqlDbType.Bit) { Value = device.IsOn }) == 1;
        }

        internal static void SyncPowerFromNetwork(int deviceId, bool isOn)
        {
            int userId = UserSession.UserID;
            if (userId <= 0) return;

            DatabaseHelper.ExecuteNonQuery("""
                UPDATE D SET IsOn = @IsOn
                FROM dbo.Devices D INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID AND D.IsOn <> @IsOn;
                """,
                IntParameter("@UserID", userId),
                IntParameter("@DeviceID", deviceId),
                new("@IsOn", SqlDbType.Bit) { Value = isOn });
        }

        // The same preview runs again under serializable isolation before deleting.
        private const string DeletePreviewQuery = """
            SELECT (SELECT COUNT_BIG(*) FROM dbo.EnergyReadings WHERE DeviceID = D.DeviceID),
                   (SELECT COUNT_BIG(*) FROM dbo.RoutineActions WHERE DeviceID = D.DeviceID),
                   (SELECT COUNT_BIG(*) FROM dbo.AutomationRules WHERE DeviceID = D.DeviceID),
                   (SELECT COUNT_BIG(*) FROM dbo.SecurityEvents WHERE DeviceID = D.DeviceID)
            FROM dbo.Devices D
            INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
            """;

        internal static DeviceDependencies? PreviewDelete(int deviceId)
        {
            using var connection = DatabaseConnection.GetConnection();
            using var command = new SqlCommand(DeletePreviewQuery, connection);
            command.Parameters.Add(SessionUser());
            command.Parameters.Add(IntParameter("@DeviceID", deviceId));
            connection.Open();
            return ReadDependencies(command);
        }

        internal static DeviceDeleteResult Delete(int deviceId, DeviceDependencies confirmed)
        {
            using var connection = DatabaseConnection.GetConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            using var command = new SqlCommand(DeletePreviewQuery, connection, transaction);
            command.Parameters.Add(SessionUser());
            command.Parameters.Add(IntParameter("@DeviceID", deviceId));
            var current = ReadDependencies(command);
            if (current is null)
                return DeviceDeleteResult.Unavailable;
            if (current != confirmed)
                return DeviceDeleteResult.DependenciesChanged;

            command.CommandText = """
                SET XACT_ABORT ON;

                DELETE FROM dbo.EnergyReadings WHERE DeviceID = @DeviceID;
                DELETE FROM dbo.RoutineActions WHERE DeviceID = @DeviceID;
                DELETE FROM dbo.AutomationRules WHERE DeviceID = @DeviceID;
                DELETE FROM dbo.SecurityEvents WHERE DeviceID = @DeviceID;

                DELETE D FROM dbo.Devices D
                INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                WHERE D.DeviceID = @DeviceID AND R.UserID = @UserID;
                IF @@ROWCOUNT <> 1
                    THROW 50001, 'The device could not be deleted.', 1;
                """;

            // Disposing an uncommitted transaction rolls it back if the batch fails.
            command.ExecuteNonQuery();
            transaction.Commit();
            return DeviceDeleteResult.Deleted;
        }

        private static DeviceDependencies? ReadDependencies(SqlCommand command)
        {
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new DeviceDependencies(reader.GetInt64(0), reader.GetInt64(1),
                    reader.GetInt64(2), reader.GetInt64(3))
                : null;
        }

        private static SqlParameter SessionUser()
        {
            int userId = UserSession.UserID;
            if (userId <= 0)
                throw new InvalidOperationException("Sign in to manage your devices.");

            return IntParameter("@UserID", userId);
        }

        private static SqlParameter IntParameter(string name, int value) =>
            new(name, SqlDbType.Int) { Value = value };
    }
}
