using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal static class EnergySettingsService
{
    internal const string HasSavingsSql = """
        SELECT CONVERT(bit, CASE WHEN COL_LENGTH(N'dbo.EnergyReadings', N'EcoSavingsKWh') IS NULL
            THEN 0 ELSE 1 END);
        """;

    internal static async Task<bool> HasRecordedSavingsAsync(CancellationToken token) =>
        await DatabaseHelper.ExecuteScalarAsync(HasSavingsSql, token).ConfigureAwait(false) is true;

    internal static event Action<int>? Changed;

    internal static void NotifyChanged(int userId)
    {
        if (userId > 0 && UserSession.UserID == userId)
            Changed?.Invoke(userId);
    }

    internal static async Task SaveEcoModeAsync(int userId, bool enabled)
    {
        if (userId <= 0 || userId != UserSession.UserID)
            throw new InvalidOperationException("Sign in before changing Eco Mode.");

        await DatabaseHelper.ExecuteNonQueryAsync("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.EnergySettings WITH (UPDLOCK, SERIALIZABLE)
                SET IsEcoModeEnabled = @Enabled, UpdatedAt = SYSDATETIME()
                WHERE UserID = @UserID;
            IF @@ROWCOUNT = 0
                INSERT dbo.EnergySettings (UserID, IsEcoModeEnabled) VALUES (@UserID, @Enabled);
            COMMIT;
            """, CancellationToken.None, new SqlParameter("@UserID", userId),
            new SqlParameter("@Enabled", enabled)).ConfigureAwait(false);

        NotifyChanged(userId);
        if (UserSession.UserID == userId && NetworkManager.Instance.IsAuthenticated)
            _ = PublishChangedAsync();
    }

    private static async Task PublishChangedAsync()
    {
        try
        {
            await NetworkManager.Instance.RequestAsync(new NetworkMessage
            {
                Type = "ENERGY_SETTINGS_CHANGED",
                RequestId = Guid.NewGuid().ToString("N")
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Energy settings refresh delivery failed: " + ex.Message);
        }
    }
}
