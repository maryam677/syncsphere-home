using System;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    public static class NotificationService
    {
        public static event Action<int, string, string, string>? NotificationCreated;
        public static event Action<int>? NotificationsChanged;

        public static bool CreateNotification(
            int userID,
            string title,
            string message,
            string notificationType)
        {
            return TryCreateNotification(
                userID,
                title,
                message,
                notificationType,
                out _);
        }

        public static bool TryCreateNotification(
            int userID,
            string title,
            string message,
            string notificationType,
            out bool suppressedByUserSettings)
        {
            return TryCreateNotification(userID, title, message, notificationType, out suppressedByUserSettings, null);
        }

        internal static bool TryCreateNotification(int userID, string title, string message,
            string notificationType, out bool suppressedByUserSettings, DateTime? sourceTimestamp)
        {
            suppressedByUserSettings = false;

            if (userID <= 0)
                return false;

            if (string.IsNullOrWhiteSpace(title) ||
                string.IsNullOrWhiteSpace(message) ||
                string.IsNullOrWhiteSpace(notificationType))
                return false;

            try
            {
                title = Truncate(title.Trim(), 100);
                message = Truncate(message.Trim(), 500);
                notificationType = Truncate(notificationType.Trim(), 50);

                if (!IsNotificationEnabled(
                    userID, notificationType))
                {
                    suppressedByUserSettings = true;
                    return false;
                }

                int rows = DatabaseHelper.ExecuteNonQuery(
                    """
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;

                    """ + AccountLockSql + """

                    IF NOT EXISTS (
                        SELECT 1 FROM dbo.DeletedNotificationKeys WHERE UserID = @UserID
                        AND EventKey = dbo.NotificationEventKey(@Title, @Message, @NotificationType, @SourceTime))
                    AND NOT EXISTS (
                        SELECT 1 FROM dbo.Notifications WHERE UserID = @UserID
                        AND CreatedAt = @SourceTime AND Title = @Title
                        AND Message = @Message AND NotificationType = @NotificationType)
                        INSERT dbo.Notifications(UserID, Title, Message, NotificationType, IsRead, CreatedAt)
                        VALUES (@UserID, @Title, @Message, @NotificationType, 0, COALESCE(@SourceTime, SYSDATETIME()));
                    COMMIT;
                    """,
                    new SqlParameter("@UserID", userID),
                    new SqlParameter("@Title", title),
                    new SqlParameter("@Message", message),
                    new SqlParameter("@NotificationType", notificationType),
                    new SqlParameter("@SourceTime", SqlDbType.DateTime2) { Value = (object?)sourceTimestamp ?? DBNull.Value });

                if (rows > 0)
                    SafeRaiseNotificationCreated(userID, title, message, notificationType);
                if (rows > 0 && !sourceTimestamp.HasValue)
                    NotifyNotificationsChanged(userID);

                return rows > 0 || sourceTimestamp.HasValue;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "Notification Error: " + ex.Message
                );

                return false;
            }
        }

        // Serialize deletion and broadcast persistence so a replay cannot race its deletion key.
        private const string AccountLockSql = """
            DECLARE @LockResult int, @Resource nvarchar(255) = CONCAT(N'SyncSphere.Notifications.', @UserID);
            EXEC @LockResult = sys.sp_getapplock @Resource, 'Exclusive', 'Transaction', 10000;
            IF @LockResult < 0 THROW 50001, 'Could not lock notifications for this account.', 1;
            """;

        internal static async Task DeleteAsync(int userId, int? notificationId, bool clearAll,
            NetworkNotificationEntry? liveItem = null)
        {
            if (userId <= 0 || userId != UserSession.UserID ||
                (!clearAll && notificationId is null && liveItem is null))
                return;

            bool changed = await SecurityNetworkingService.Instance.DeleteNotificationsAsync(userId, notificationId,
                clearAll, liveItem).ConfigureAwait(false);
            NotifyNotificationsChanged(userId);
            if (changed)
                _ = PublishDeletionAsync(userId);
        }

        internal static async Task<bool> DeleteStoredAsync(int userId, int? notificationId, bool clearAll,
            IReadOnlyList<NetworkNotificationEntry> live)
        {
            object? result = await DatabaseHelper.ExecuteScalarAsync("""
                SET XACT_ABORT ON;
                SET NOCOUNT ON;
                BEGIN TRANSACTION;

                """ + AccountLockSql + """

                DECLARE @Keys TABLE (EventKey binary(32) NOT NULL);
                INSERT @Keys
                SELECT dbo.NotificationEventKey(Title, Message, NotificationType, Timestamp)
                FROM OPENJSON(@Live) WITH (
                    Title nvarchar(100), Message nvarchar(500),
                    NotificationType nvarchar(50), Timestamp datetime2(7));

                DECLARE @Deleted TABLE (
                    Title nvarchar(100), Message nvarchar(500),
                    NotificationType nvarchar(50), CreatedAt datetime2(7));
                DELETE N
                    OUTPUT deleted.Title, deleted.Message, deleted.NotificationType, deleted.CreatedAt INTO @Deleted
                FROM dbo.Notifications N
                WHERE N.UserID = @UserID AND (@ClearAll = 1 OR N.NotificationID = @NotificationID
                    OR dbo.NotificationEventKey(N.Title, N.Message, N.NotificationType, N.CreatedAt)
                        IN (SELECT EventKey FROM @Keys));

                DECLARE @Affected int = @@ROWCOUNT;
                INSERT @Keys
                SELECT dbo.NotificationEventKey(Title, Message, NotificationType, CreatedAt) FROM @Deleted;

                INSERT dbo.DeletedNotificationKeys (UserID, EventKey)
                SELECT DISTINCT @UserID, K.EventKey
                FROM @Keys K
                WHERE NOT EXISTS (SELECT 1 FROM dbo.DeletedNotificationKeys D
                    WHERE D.UserID = @UserID AND D.EventKey = K.EventKey);
                SET @Affected += @@ROWCOUNT;
                COMMIT;
                SELECT @Affected;
                """, CancellationToken.None,
                new SqlParameter("@UserID", userId),
                new SqlParameter("@NotificationID", SqlDbType.Int) { Value = (object?)notificationId ?? DBNull.Value },
                new SqlParameter("@ClearAll", clearAll),
                LiveParameter(live)).ConfigureAwait(false);
            return Convert.ToInt32(result) > 0;
        }

        internal static async Task<IReadOnlyList<NetworkNotificationEntry>> GetUnsavedAsync(
            int userId, CancellationToken token = default)
        {
            var live = SecurityNetworkingService.Instance.GetUnsavedNotificationsForUser(userId);
            if (live.Count == 0)
                return live;

            try
            {
                using DataTable visible = await DatabaseHelper.ExecuteQueryAsync("""
                    SELECT L.ItemIndex FROM OPENJSON(@Live) WITH (
                        ItemIndex int, Title nvarchar(100), Message nvarchar(500),
                        NotificationType nvarchar(50), Timestamp datetime2(7)) L
                    CROSS APPLY (VALUES (dbo.NotificationEventKey(
                        L.Title, L.Message, L.NotificationType, L.Timestamp))) K(EventKey)
                    WHERE NOT EXISTS (SELECT 1 FROM dbo.DeletedNotificationKeys D
                        WHERE D.UserID = @UserID AND D.EventKey = K.EventKey)
                    AND NOT EXISTS (SELECT 1 FROM dbo.Notifications N
                        WHERE N.UserID = @UserID AND N.CreatedAt = L.Timestamp AND N.Title = L.Title
                          AND N.Message = L.Message AND N.NotificationType = L.NotificationType);
                    """, token, new SqlParameter("@UserID", userId), LiveParameter(live)).ConfigureAwait(false);
                var remaining = visible.Rows.Cast<DataRow>().Select(row => live[row.Field<int>("ItemIndex")])
                    .OrderByDescending(item => item.Timestamp).ToArray();
                SecurityNetworkingService.Instance.RemoveCachedNotifications(live.Except(remaining));
                return remaining;
            }
            catch (SqlException) when (!token.IsCancellationRequested)
            {
                return live;
            }
        }

        private static SqlParameter LiveParameter(IReadOnlyList<NetworkNotificationEntry> live) =>
            new("@Live", SqlDbType.NVarChar, -1)
            {
                Value = JsonSerializer.Serialize(live.Select((item, index) => new
                {
                    ItemIndex = index, item.Title, item.Message, item.NotificationType,
                    Timestamp = DateTime.SpecifyKind(item.Timestamp, DateTimeKind.Unspecified)
                }))
            };

        private static async Task PublishDeletionAsync(int userId)
        {
            var network = NetworkManager.Instance;
            if (!network.IsAuthenticated || UserSession.UserID != userId)
                return;
            try
            {
                await network.RequestAsync(new NetworkMessage
                {
                    Type = "NOTIFICATIONS_CHANGED",
                    RequestId = Guid.NewGuid().ToString("N")
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Notification refresh delivery failed: " + ex.Message);
            }
        }

        public static void NotifyNotificationsChanged(int userID)
        {
            if (userID <= 0)
                return;

            Action<int>? handler = NotificationsChanged;
            if (handler == null)
                return;

            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((Action<int>)subscriber)(userID);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        "Notification Changed Subscriber Error: " + ex.Message
                    );
                }
            }
        }

        private static void SafeRaiseNotificationCreated(
            int userID,
            string title,
            string message,
            string notificationType)
        {
            Action<int, string, string, string>? handler = NotificationCreated;
            if (handler == null)
                return;

            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((Action<int, string, string, string>)subscriber)(
                        userID, title, message, notificationType);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        "Notification Created Subscriber Error: " + ex.Message
                    );
                }
            }
        }

        internal static string Truncate(string value, int maxLength)
        {
            return value.Length <= maxLength ? value : value[..maxLength];
        }

        private static bool IsNotificationEnabled(
            int userID,
            string notificationType)
        {
            string columnName;

            switch (notificationType.ToLowerInvariant())
            {
                case "security":
                    columnName = "SecurityAlerts";
                    break;

                case "device":
                case "lighting":
                    columnName = "DeviceNotifications";
                    break;

                case "automation":
                    columnName = "AutomationUpdates";
                    break;

                case "system":
                case "energy":
                    return true;

                default:
                    return false;
            }

            object? result =
                DatabaseHelper.ExecuteScalar(

                $@"SELECT {columnName}
                   FROM dbo.UserSettings
                   WHERE UserID = @UserID",

                new SqlParameter(
                    "@UserID", userID)
            );

            if (result == null ||
                result == DBNull.Value)
            {
                return false;
            }

            return Convert.ToBoolean(result);
        }

        public static int GetUnreadCount(int userID)
        {
            if (userID <= 0)
                return 0;

            object? result =
                DatabaseHelper.ExecuteScalar(

                @"SELECT COUNT(*)
                  FROM dbo.Notifications
                  WHERE UserID = @UserID
                    AND IsRead = 0",

                new SqlParameter(
                    "@UserID", userID)
            );

            return Convert.ToInt32(result);
        }
    }
}