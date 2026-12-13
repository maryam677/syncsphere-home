using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal static class EnergyPowerModel
{
    // Values are fractions of normal active power retained in Eco Mode.
    private static readonly decimal Ac = Factor("AC", .80m);
    private static readonly decimal Lighting = Factor("LIGHTING", .85m);
    private static readonly decimal Tv = Factor("TV", .75m);
    private static readonly decimal Computer = Factor("COMPUTER", .70m);

    internal static string ActiveDevicesSql(bool forRecording = false) => $"""
        SELECT D.DeviceID, D.DeviceType,
               CASE WHEN {LightingRepository.TypeSql} IN {LightingRepository.LightTypes}
                    THEN {LightingRepository.SavedLevelSql} ELSE 100 END,
               COALESCE(ES.IsEcoModeEnabled, CONVERT(bit, 0)), D.DeviceName
        FROM dbo.Devices D {(forRecording ? "WITH (UPDLOCK)" : "")}
        JOIN dbo.Rooms R {(forRecording ? "WITH (HOLDLOCK)" : "")} ON R.RoomID = D.RoomID
        LEFT JOIN dbo.DeviceLightingSettings S ON S.DeviceID = D.DeviceID
        LEFT JOIN dbo.LightingSettings F ON F.RoomID = D.RoomID
        LEFT JOIN dbo.EnergySettings ES ON ES.UserID = R.UserID
        WHERE R.UserID = @UserID AND D.IsOn = 1 AND D.IsOnline = 1
        """;

    internal static (decimal Normal, decimal Actual) Watts(string type, int brightness, bool eco, string? deviceName = null)
    {
        string normalized = Normalize(type);
        if (normalized == "TEMPERATURE" && deviceName is not null)
        {
            string name = Normalize(deviceName);
            if (name.Contains("AIR CONDITIONER", StringComparison.Ordinal) ||
                name.Trim('(', ')').Split(' ').Contains("AC"))
                normalized = "AC";
        }
        bool light = LightingRepository.IsLightingType(type) || normalized == "LED";
        decimal normal = light ? EnergyConsumptionSimulator.GetLightingWatts(brightness)
            : EnergyConsumptionSimulator.EstimateWatts(normalized);
        if (!eco)
            return (normal, normal);

        decimal factor = light ? Lighting : normalized switch
        {
            "AC" or "SMART AC" or "AIR CONDITIONER" or "SMART AIR CONDITIONER" => Ac,
            "TV" or "SMART TV" or "TELEVISION" or "ENTERTAINMENT" => Tv,
            "COMPUTER" or "PC" or "DESKTOP" or "DESKTOP COMPUTER" or "LAPTOP" or "NOTEBOOK" => Computer,
            _ => 1m
        };
        return (normal, normal * factor);
    }

    internal static string FormatUsage(decimal kwh) =>
        kwh is > 0 and < 0.0001m ? "<0.0001 kWh" : $"{kwh:0.00##} kWh";

    internal static string Normalize(string type) => string.Join(" ", type.Trim().ToUpperInvariant()
        .Split([' ', '-', '_', '\t'], StringSplitOptions.RemoveEmptyEntries));

    internal static async Task<decimal> ReadDemandAsync(int userId, CancellationToken token)
    {
        var (enabled, normal, reduced) = await ReadLiveAsync(userId, token).ConfigureAwait(false);
        return enabled ? reduced : normal;
    }

    internal static async Task<(bool Enabled, decimal Normal, decimal Reduced)> ReadLiveAsync(
        int userId, CancellationToken token)
    {
        using var table = await DatabaseHelper.ExecuteQueryAsync("""
            SELECT ES.IsEcoModeEnabled, A.DeviceType, A.Brightness, A.DeviceName
            FROM dbo.Users U
            LEFT JOIN dbo.EnergySettings ES ON ES.UserID = U.UserID
            OUTER APPLY (
            """ + "\n" + ActiveDevicesSql() + """

            ) A(DeviceID, DeviceType, Brightness, Eco, DeviceName)
            WHERE U.UserID = @UserID;
            """, token, new SqlParameter("@UserID", userId)).ConfigureAwait(false);

        bool enabled = table.Rows.Count > 0 && table.Rows[0].Field<bool?>(0) == true;
        decimal normalWatts = 0m;
        decimal reducedWatts = 0m;
        foreach (DataRow row in table.Rows)
        {
            if (row.Field<string>(1) is not { } type)
                continue;
            var (normal, actual) = Watts(type, row.Field<int>(2), eco: true, row.Field<string>(3));
            normalWatts += normal;
            reducedWatts += actual;
        }
        return (enabled, normalWatts, reducedWatts);
    }

    private static decimal Factor(string category, decimal fallback) =>
        decimal.TryParse(Environment.GetEnvironmentVariable($"SYNCSPHERE_ECO_{category}_FACTOR"),
            NumberStyles.Number, CultureInfo.InvariantCulture, out decimal factor) &&
        factor is >= .50m and <= 1m ? factor : fallback;
}
