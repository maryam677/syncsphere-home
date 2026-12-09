using System;
using System.Data;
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

                    @"INSERT INTO dbo.Notifications
                      (
                          UserID,
                          Title,
                          Message,
                          NotificationType,
                          IsRead,
                          CreatedAt
                      )
                      VALUES
                      (
                          @UserID,
                          @Title,
                          @Message,
                          @NotificationType,
                          0,
                          SYSDATETIME()
                      )",

                    new SqlParameter(
                        "@UserID", userID),

                    new SqlParameter(
                        "@Title", title),

                    new SqlParameter(
                        "@Message", message),

                    new SqlParameter(
                        "@NotificationType",
                        notificationType)
                );

                if (rows > 0)
                {
                    SafeRaiseNotificationCreated(userID, title, message, notificationType);
                    NotifyNotificationsChanged(userID);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "Notification Error: " + ex.Message
                );

                return false;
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

        private static string Truncate(string value, int maxLength)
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