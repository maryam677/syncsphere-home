using System.Data;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal static class Registration
{
    // The caller validates input before dispatching this unit of work off the UI thread.
    internal static int? Create(string fullName, string email, string password)
    {
        string passwordHash =
            PasswordHelper.HashPassword(password);

        using SqlConnection connection =
            DatabaseConnection.GetConnection();

        connection.Open();

        using SqlTransaction transaction =
            connection.BeginTransaction(
                IsolationLevel.Serializable);

        // Check if email already exists
        string checkQuery = @"
            SELECT COUNT(*)
            FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
            WHERE Email = @Email";

        using SqlCommand checkCommand =
            new SqlCommand(
                checkQuery, connection, transaction);

        checkCommand.Parameters.Add(
            "@Email", SqlDbType.NVarChar, 150).Value = email;

        int count = Convert.ToInt32(
            checkCommand.ExecuteScalar());

        if (count > 0)
        {
            transaction.Rollback();
            return null;
        }

        // Insert new user
        string insertUserQuery = @"
            INSERT INTO dbo.Users
            (
                FullName,
                Email,
                PasswordHash,
                CreatedAt,
                AccountType,
                TermsAcceptedAt
            )
            OUTPUT INSERTED.UserID
            VALUES
            (
                @FullName,
                @Email,
                @PasswordHash,
                SYSDATETIME(),
                'Home Owner',
                SYSDATETIME()
            )";

        using SqlCommand userCommand =
            new SqlCommand(
                insertUserQuery, connection, transaction);

        userCommand.Parameters.Add(
            "@FullName", SqlDbType.NVarChar, 100).Value =
            fullName;

        userCommand.Parameters.Add(
            "@Email", SqlDbType.NVarChar, 150).Value =
            email;

        userCommand.Parameters.Add(
            "@PasswordHash", SqlDbType.NVarChar, 255).Value =
            passwordHash;

        int userID = Convert.ToInt32(
            userCommand.ExecuteScalar());

        // Create default user settings
        string settingsQuery = @"
            INSERT INTO dbo.UserSettings
            (
                UserID,
                TwoFactorEnabled,
                SecurityAlerts,
                DeviceNotifications,
                AutomationUpdates,
                Theme,
                Language,
                UpdatedAt
            )
            VALUES
            (
                @UserID,
                0,
                1,
                1,
                1,
                'Dark',
                'English',
                SYSDATETIME()
            )";

        using SqlCommand settingsCommand =
            new SqlCommand(
                settingsQuery, connection, transaction);

        settingsCommand.Parameters.Add(
            "@UserID", SqlDbType.Int).Value = userID;

        settingsCommand.ExecuteNonQuery();

        transaction.Commit();

        return userID;
    }
}
