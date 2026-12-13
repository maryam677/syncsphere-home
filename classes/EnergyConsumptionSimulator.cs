using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes;

internal sealed class EnergyConsumptionSimulator(int userId)
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private readonly object lifecycle = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly Dictionary<int, decimal> remainders = [];
    private Task? runTask;
    private Task? stopTask;

    internal int UserId => userId;
    internal event EventHandler? IntervalSampled;

    internal void Start()
    {
        lock (lifecycle)
        {
            if (stopTask is null && UserSession.UserID == userId && userId > 0)
                runTask ??= RunAsync(cancellation.Token);
        }
    }

    internal Task StopAsync()
    {
        lock (lifecycle)
            return stopTask ??= StopCoreAsync();
    }

    private async Task StopCoreAsync()
    {
        try
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
            if (runTask is not null)
                await runTask.ConfigureAwait(false);
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(Interval);
        long previousTick = Stopwatch.GetTimestamp();
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (UserSession.UserID != userId)
                    return;

                long now = Stopwatch.GetTimestamp();
                TimeSpan elapsed = Stopwatch.GetElapsedTime(previousTick, now);
                previousTick = now;

                // A suspended process cannot observe device state during missed intervals.
                if (elapsed > Interval * 2)
                    continue;

                try
                {
                    await RecordIntervalAsync(DateTimeOffset.UtcNow, elapsed, token).ConfigureAwait(false);
                    // A peer may have recorded the interval first. Refresh from SQL in either case.
                    IntervalSampled?.Invoke(this, EventArgs.Empty);
                }
                catch (SqlException ex) when (!token.IsCancellationRequested)
                {
                    Debug.WriteLine($"Energy simulation for user {userId} failed. {ex}");
                }
                catch (InvalidOperationException ex)
                {
                    Debug.WriteLine($"Energy simulation for user {userId} failed. {ex}");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The owning session closed.
        }
        catch (SqlException) when (token.IsCancellationRequested)
        {
            // SqlClient can report a canceled command as a SQL error.
        }
    }

    internal async Task<int> RecordIntervalAsync(DateTimeOffset sampleTime, TimeSpan elapsed, CancellationToken token)
    {
        if (elapsed <= TimeSpan.Zero || UserSession.UserID != userId)
            return 0;

        using var connection = DatabaseConnection.GetConnection();
        await connection.OpenAsync(token).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token).ConfigureAwait(false);
        using var command = new SqlCommand("""
            DECLARE @Result int;
            EXEC @Result = sys.sp_getapplock
                @Resource = @LockName, @LockMode = 'Exclusive', @LockOwner = 'Transaction',
                @LockTimeout = 0;
            SELECT @Result, COLUMNPROPERTY(OBJECT_ID('dbo.EnergyReadings'), 'EnergyKWh', 'Scale');
            """, connection, transaction);
        command.Parameters.Add("@LockName", SqlDbType.NVarChar, 255).Value = $"SmartHome.EnergySimulator.{userId}";
        int lockResult, scale;
        using (var metadata = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            await metadata.ReadAsync(token).ConfigureAwait(false);
            lockResult = metadata.GetInt32(0);
            scale = Math.Min(8, metadata.GetInt32(1));
        }
        if (lockResult == -1)
            return 0; // Another instance is recording this user's interval.
        if (lockResult < 0)
            throw new InvalidOperationException($"Could not acquire the energy simulator lock ({lockResult}).");

        DateTime readingTime = GetReadingTime(sampleTime);
        command.Parameters.Clear();
        command.Parameters.Add("@UserID", SqlDbType.Int).Value = userId;
        command.Parameters.Add(new SqlParameter("@ReadingTime", SqlDbType.DateTime2) { Scale = 7, Value = readingTime });
        command.CommandText = EnergyPowerModel.ActiveDevicesSql(forRecording: true) + """

              AND NOT EXISTS (
                  SELECT 1 FROM dbo.EnergyReadings E
                  WHERE E.DeviceID = D.DeviceID AND E.ReadingTime = @ReadingTime
              );
            """;

        var readings = new List<Reading>();
        var nextRemainders = new Dictionary<int, decimal>();
        decimal kwhPerWatt = elapsed.Ticks / (1000m * TimeSpan.TicksPerHour);
        using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                int deviceId = reader.GetInt32(0);
                string type = reader.GetString(1);
                var (normalWatts, actualWatts) = EnergyPowerModel.Watts(type, reader.GetInt32(2), reader.GetBoolean(3), reader.GetString(4));
                decimal exact = actualWatts * kwhPerWatt;
                decimal saved = decimal.Round((normalWatts - actualWatts) * kwhPerWatt, 8);
                exact += remainders.GetValueOrDefault(deviceId);
                decimal stored = Math.Max(0, decimal.Round(exact, scale, MidpointRounding.AwayFromZero));
                readings.Add(new Reading(deviceId, stored, saved));
                nextRemainders.Add(deviceId, exact - stored);
            }
        }

        if (readings.Count == 0 || UserSession.UserID != userId)
            return 0;

        command.CommandText = EnergySettingsService.HasSavingsSql;
        bool recordsSavings = await command.ExecuteScalarAsync(token).ConfigureAwait(false) is true;
        command.Parameters.Add("@Readings", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(readings);
        string savingsColumn = recordsSavings ? ", EcoSavingsKWh" : "";
        string savingsValue = recordsSavings ? ", Reading.EcoSavingsKwh" : "";
        command.CommandText = $"""
            INSERT dbo.EnergyReadings (DeviceID, ReadingTime, EnergyKWh{savingsColumn})
            SELECT D.DeviceID, @ReadingTime, Reading.Kwh{savingsValue}
            FROM OPENJSON(@Readings) WITH (DeviceId int, Kwh decimal(16,8), EcoSavingsKwh decimal(16,8)) Reading
            INNER JOIN dbo.Devices D ON D.DeviceID = Reading.DeviceId
            INNER JOIN dbo.Rooms R ON R.RoomID = D.RoomID
            WHERE R.UserID = @UserID AND D.IsOn = 1 AND D.IsOnline = 1
              AND NOT EXISTS (
                  SELECT 1 FROM dbo.EnergyReadings E
                  WHERE E.DeviceID = D.DeviceID AND E.ReadingTime = @ReadingTime
              );
            """;
        int inserted = await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        if (inserted != readings.Count || UserSession.UserID != userId)
            return 0; // Disposal rolls back this batch and leaves the carry unchanged.

        token.ThrowIfCancellationRequested();
        await transaction.CommitAsync(token).ConfigureAwait(false);
        foreach (var (deviceId, remainder) in nextRemainders)
            remainders[deviceId] = remainder;
        return inserted;
    }

    private static DateTime GetReadingTime(DateTimeOffset sampleTime)
    {
        long utcTicks = sampleTime.UtcTicks;
        var slot = new DateTimeOffset(utcTicks - utcTicks % Interval.Ticks, TimeSpan.Zero);
        var local = slot.ToLocalTime();
        // Keep existing local-date chart grouping while distinguishing repeated daylight-saving slots.
        return TimeZoneInfo.Local.IsAmbiguousTime(local.DateTime)
            ? local.DateTime.AddTicks((long)local.Offset.TotalMinutes + 1441)
            : local.DateTime;
    }

    internal static decimal GetLightingWatts(int brightness) => 9m * brightness / 100m;

    // Typical running watts, not measured usage. Generic types use a modest smart-device estimate.
    internal static int EstimateWatts(string deviceType) => EnergyPowerModel.Normalize(deviceType) switch
    {
        "LIGHTING" or "LIGHT" or "SMART LIGHT" or "BULB" or "SMART BULB" or "LED" => 9,
        "CAMERA" or "SECURITY CAMERA" or "SMART CAMERA" or "IP CAMERA" or "SECURITY" => 8,
        "LOCK" or "SMART LOCK" or "DOOR LOCK" or "SMART DOOR LOCK" or
        "SMOKE DETECTOR" or "SMOKE ALARM" or "MOTION SENSOR" or "SMART MOTION SENSOR" or "PIR SENSOR" or
        "MOTION DETECTOR" or "DOOR SENSOR" or "WINDOW SENSOR" or "DOOR WINDOW SENSOR" or "CONTACT SENSOR" or
        "DOOR AND WINDOW SENSOR" or "DOOR CONTACT SENSOR" or "WINDOW CONTACT SENSOR" => 2,
        "ALARM" or "SECURITY ALARM" or "SIREN" => 8,
        "TV" or "SMART TV" or "TELEVISION" or "ENTERTAINMENT" => 100,
        "AC" or "SMART AC" or "AIR CONDITIONER" or "SMART AIR CONDITIONER" => 1200,
        "TEMPERATURE" or "THERMOSTAT" or "SMART THERMOSTAT" or "CLIMATE" => 5,
        "SMART PLUG" or "SMART OUTLET" or "PLUG" => 2,
        "GARAGE DOOR" or "GARAGE CONTROLLER" or "GARAGE" => 8,
        "CURTAIN CONTROLLER" or "CURTAINS" or "SMART CURTAINS" => 5,
        "SPEAKER" or "SMART SPEAKER" or "SOUNDBAR" => 15,
        "FRIDGE" or "REFRIGERATOR" => 120,
        "COMPUTER" or "PC" or "DESKTOP" or "DESKTOP COMPUTER" => 100,
        "LAPTOP" or "NOTEBOOK" => 45,
        "FAN" or "SMART FAN" => 45,
        "HEATER" or "SPACE HEATER" => 1500,
        "WASHING MACHINE" or "WASHER" => 500,
        _ => 25
    };

    private sealed record Reading(int DeviceId, decimal Kwh, decimal EcoSavingsKwh);
}
