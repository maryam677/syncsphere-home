using System.Data;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal sealed record LightingDevice(int Id, int RoomId, string Room, string RoomType, string Name,
    bool On, bool Online, int Level, string Color, bool Favorite, bool SupportsColor)
{
    internal int Brightness => On ? Level : 0;
}

internal sealed record LightingSample(int RoomId, int Brightness, DateTime Time);
internal sealed record LightingRoom(int Id, string Name);
internal sealed record LightingSnapshot(List<LightingDevice> Devices, List<LightingSample> History, List<LightingRoom> Rooms);
internal sealed partial class LightingRepository
{
    internal async Task<LightingSnapshot> LoadAsync(int userId, CancellationToken token)
    {
        ValidateUser(userId);
        using var connection = DatabaseConnection.GetConnection();
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var command = new SqlCommand($"""
            SELECT D.DeviceID, R.RoomID, R.RoomName, R.RoomType, D.DeviceName, D.IsOn, D.IsOnline,
                   {SavedLevelSql},
                   {StoredColor},
                   CAST(COALESCE(S.IsFavorite, F.IsFavorite, 0) AS bit),
                   CAST(CASE WHEN {TypeSql} IN {ColorTypes} THEN 1 ELSE 0 END AS bit)
            {Owned}
            ORDER BY R.RoomName, R.RoomID, D.DeviceName, D.DeviceID;
            SELECT TOP (160) H.RoomID, H.Brightness, H.RecordedAt
            FROM dbo.LightingHistory H JOIN dbo.Rooms R ON R.RoomID=H.RoomID
            WHERE R.UserID=@UserID AND (H.ActionType IS NULL OR H.ActionType='RoomBrightness')
            ORDER BY H.RecordedAt DESC, H.HistoryID DESC;
            SELECT RoomID, RoomName FROM dbo.Rooms WHERE UserID=@UserID ORDER BY RoomName, RoomID;
            """, connection);
        command.Parameters.Add(Parameter("@UserID", SqlDbType.Int, userId));
        var devices = new List<LightingDevice>();
        var history = new List<LightingSample>();
        using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
            devices.Add(new(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetBoolean(5), reader.GetBoolean(6), reader.GetInt32(7),
                reader.GetString(8), reader.GetBoolean(9), reader.GetBoolean(10)));
        await reader.NextResultAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
            history.Add(new(reader.GetInt32(0), reader.GetByte(1), reader.GetDateTime(2)));
        var rooms = new List<LightingRoom>();
        await reader.NextResultAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
            rooms.Add(new(reader.GetInt32(0), reader.GetString(1)));
        return new(devices, history, rooms);
    }

    internal DataTable ReadActivity(int userId, int? roomId)
    {
        ValidateUser(userId);
        return DatabaseHelper.ExecuteQuery("""
            SELECT TOP (100) H.RecordedAt AS [Recorded], R.RoomName AS [Room],
                CASE WHEN H.DeviceID IS NULL THEN 'Room sample'
                     ELSE COALESCE(D.DeviceName, CONCAT('Device #', H.DeviceID)) END AS [Light],
                COALESCE(H.ActionType, 'Brightness sample') AS [Action],
                H.PreviousValue AS [Previous],
                COALESCE(H.NewValue, CONCAT(H.Brightness, '%')) AS [New]
            FROM dbo.LightingHistory H
            JOIN dbo.Rooms R ON R.RoomID=H.RoomID
            LEFT JOIN dbo.Devices D ON D.DeviceID=H.DeviceID AND D.RoomID=H.RoomID
            WHERE R.UserID=@UserID AND (@RoomID IS NULL OR H.RoomID=@RoomID)
              AND (H.ActionType IS NULL OR H.ActionType<>'RoomBrightness')
            ORDER BY H.RecordedAt DESC, H.HistoryID DESC;
            """, Parameter("@UserID", SqlDbType.Int, userId), Parameter("@RoomID", SqlDbType.Int, roomId));
    }

    internal async Task<LightingResult> ChangeAsync(int userId, LightingChange change, CancellationToken token)
    {
        ValidateUser(userId);
        using var connection = DatabaseConnection.GetConnection();
        await connection.OpenAsync(token).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
            IsolationLevel.Serializable, token).ConfigureAwait(false);
        var result = await ChangeAsync(connection, transaction, userId, change, token).ConfigureAwait(false);
        ValidateUser(userId);
        token.ThrowIfCancellationRequested();
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return result;
    }

    internal static async Task<LightingResult> ChangeAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, LightingChange change, CancellationToken token, IReadOnlyCollection<int>? deviceIds = null)
    {
        ValidateUser(userId);
        var result = await ApplyChangeAsync(connection, transaction, userId, change, token, deviceIds).ConfigureAwait(false);
        ValidateUser(userId);
        return result;
    }

    private static void ValidateUser(int userId)
    {
        if (userId <= 0 || userId != UserSession.UserID)
            throw new InvalidOperationException("Sign in to control your lights.");
    }

}
