using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    public enum EnergyReportPeriod
    {
        Last7Days,
        Last30Days,
        Last6Months,
        AllTime,
        Today,
        Custom
    }

    public enum EnergyOperationState
    {
        Ready,
        Processing,
        Completed,
        Cancelled,
        Failed
    }

    public sealed record EnergyReportProgress(
        int Percentage,
        EnergyOperationState State,
        string Stage,
        string DetailMessage);

    public sealed class DeviceEnergyReportItem
    {
        public int DeviceId { get; init; }
        internal int RoomId { get; init; }
        public string DeviceName { get; init; } = "";
        public string RoomName { get; init; } = "";
        public string DeviceType { get; init; } = "";
        public bool IsOn { get; init; }
        public bool IsOnline { get; init; }
        public int ReadingsCount { get; init; }
        public decimal TotalEnergyKWh { get; init; }
        public decimal AverageDailyKWh { get; init; }
        public decimal EstimatedCost { get; init; }
        public decimal Co2EmissionsKg { get; init; }
        public decimal SharePercentage { get; init; }
        public string PeakHourLabel { get; init; } = "N/A";
        public decimal ProjectedMonthlyKWh { get; init; }
        public string EfficiencyRating { get; init; } = "Normal";
    }

    public sealed class RoomEnergyReportItem
    {
        public string RoomName { get; init; } = "";
        public int DeviceCount { get; init; }
        public decimal TotalEnergyKWh { get; init; }
        public decimal EstimatedCost { get; init; }
        public decimal SharePercentage { get; init; }
    }

    public sealed class EnergyReportResult
    {
        public DateTime GeneratedAt { get; init; }
        public string PeriodLabel { get; init; } = "";
        public string CurrencyCode { get; init; } = "USD";
        public bool HasEnergySettings { get; init; }
        public decimal ElectricityRate { get; init; }
        public decimal Co2Factor { get; init; }
        public bool IsEcoModeEnabled { get; init; }
        public int TotalReadingsAnalyzed { get; init; }
        public decimal TotalEnergyKWh { get; init; }
        public decimal TotalCost { get; init; }
        public decimal TotalCo2Kg { get; init; }
        public decimal ProjectedMonthlyEnergyKWh { get; init; }
        public decimal ProjectedMonthlyCost { get; init; }
        public bool HasRecordedEcoSavings { get; init; }
        public decimal EcoSavingsKWh { get; init; }
        public decimal EcoSavingsCost { get; init; }
        public decimal EcoAvoidedCo2Kg => EcoSavingsKWh * Co2Factor;
        public decimal? PreviousPeriodEnergyKWh { get; init; }
        public DateTime? SolarReadingTime { get; init; }
        public decimal SolarGenerationKWh { get; init; }
        public decimal? BatteryPercentage { get; init; }
        public decimal? NetGridEnergyKWh { get; init; }
        public string PeakHourSummary { get; init; } = "N/A";
        public string HighestConsumerName { get; init; } = "N/A";
        public TimeSpan ElapsedDuration { get; init; }
        public int WorkerThreadId { get; init; }
        public int ReportRunNumber { get; init; }
        public IReadOnlyList<DeviceEnergyReportItem> Devices { get; init; } = Array.Empty<DeviceEnergyReportItem>();
        public IReadOnlyList<RoomEnergyReportItem> Rooms { get; init; } = Array.Empty<RoomEnergyReportItem>();
        public IReadOnlyList<string> Insights { get; init; } = Array.Empty<string>();
    }

    public sealed record EnergyReportServiceStats(
        int CompletedCount,
        int CancelledCount,
        int FailedCount,
        DateTime? LastGeneratedAt);

    /// <summary>
    /// Asynchronous background service that calculates detailed Smart Home energy consumption reports
    /// using Task.Run, async/await, IProgress&lt;T&gt;, CancellationToken, and lock-based synchronization.
    /// </summary>
    public sealed class EnergyReportService
    {
        private static readonly object statsLock = new();
        private static int completedReportsCount;
        private static int cancelledReportsCount;
        private static int failedReportsCount;
        private static DateTime? lastGeneratedAt;

        public static EnergyReportServiceStats GetStatistics()
        {
            lock (statsLock)
            {
                return new EnergyReportServiceStats(
                    completedReportsCount,
                    cancelledReportsCount,
                    failedReportsCount,
                    lastGeneratedAt);
            }
        }

        public static string GetPeriodLabel(EnergyReportPeriod period) => period switch
        {
            EnergyReportPeriod.Last7Days => "Last 7 Days",
            EnergyReportPeriod.Last30Days => "Last 30 Days",
            EnergyReportPeriod.Last6Months => "Last 6 Months",
            EnergyReportPeriod.Today => "Today",
            EnergyReportPeriod.Custom => "Custom date range",
            _ => "All Recorded Readings"
        };

        public async Task<EnergyReportResult> GenerateReportAsync(
            int userId,
            EnergyReportPeriod period,
            IProgress<EnergyReportProgress>? progress,
            CancellationToken cancellationToken,
            DateTime? customStart = null,
            DateTime? customEnd = null)
        {
            if (userId <= 0)
                throw new InvalidOperationException("Please log in to generate an energy report.");

            DateTime today = DateTime.Today;
            DateTime endDay = period == EnergyReportPeriod.Custom && customEnd.HasValue ? customEnd.Value.Date : today;
            DateTime? startDate = period switch
            {
                EnergyReportPeriod.Today => today,
                EnergyReportPeriod.Last7Days => today.AddDays(-6),
                EnergyReportPeriod.Last30Days => today.AddDays(-29),
                EnergyReportPeriod.Last6Months => today.AddMonths(-6),
                EnergyReportPeriod.Custom => customStart?.Date,
                _ => null
            };
            if (period == EnergyReportPeriod.Custom &&
                (!startDate.HasValue || !customEnd.HasValue || startDate.Value > endDay || endDay > today))
                throw new ArgumentException("Choose a start and end date in order, ending no later than today.");

            DateTime endExclusive = endDay.AddDays(1);
            int defaultDays = startDate.HasValue ? (endExclusive - startDate.Value).Days : 1;
            string periodLabel = period == EnergyReportPeriod.Custom
                ? $"{startDate:yyyy-MM-dd} to {endDay:yyyy-MM-dd}"
                : GetPeriodLabel(period);
            var stopwatch = Stopwatch.StartNew();

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new EnergyReportProgress(
                    5,
                    EnergyOperationState.Processing,
                    "Loading Settings",
                    $"Loading tariff rates and eco configuration for {periodLabel}..."));

                // Stage 1: Load Energy Settings & Solar/Battery asynchronously from SQL Server
                using DataTable settingsTable = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT TOP 1 ElectricityRate, CO2Factor, CurrencyCode, IsEcoModeEnabled
                      FROM dbo.EnergySettings
                      WHERE UserID = @UserID;",
                    cancellationToken,
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId }).ConfigureAwait(false);

                decimal electricityRate = 0m;
                decimal co2Factor = 0m;
                string currencyCode = "";
                bool isEcoModeEnabled = false;
                bool hasEnergySettings = settingsTable.Rows.Count > 0;

                if (settingsTable.Rows.Count > 0)
                {
                    DataRow sRow = settingsTable.Rows[0];
                    electricityRate = Convert.ToDecimal(sRow["ElectricityRate"]);
                    co2Factor = Convert.ToDecimal(sRow["CO2Factor"]);
                    currencyCode = Convert.ToString(sRow["CurrencyCode"])?.Trim() ?? "USD";
                    isEcoModeEnabled = Convert.ToBoolean(sRow["IsEcoModeEnabled"]);
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new EnergyReportProgress(
                    8,
                    EnergyOperationState.Processing,
                    "Loading Solar & Battery",
                    "Reading latest solar generation and backup battery metrics..."));

                using DataTable solarTable = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT TOP 1 SolarGenerationKWh, BatteryPercentage, ReadingTime
                      FROM dbo.SolarBatteryReadings
                      WHERE UserID = @UserID AND (@StartDate IS NULL OR ReadingTime >= @StartDate)
                        AND ReadingTime < @EndExclusive
                      ORDER BY ReadingTime DESC, ReadingID DESC;",
                    cancellationToken,
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId },
                    new SqlParameter("@StartDate", SqlDbType.DateTime2) { Value = (object?)startDate ?? DBNull.Value },
                    new SqlParameter("@EndExclusive", SqlDbType.DateTime2) { Value = endExclusive }).ConfigureAwait(false);

                DateTime? solarReadingTime = null;
                decimal solarGenerationKWh = 0m;
                decimal? batteryPercentage = null;
                if (solarTable.Rows.Count > 0)
                {
                    solarReadingTime = solarTable.Rows[0].Field<DateTime>("ReadingTime");
                    solarGenerationKWh = Convert.ToDecimal(solarTable.Rows[0]["SolarGenerationKWh"]);
                    batteryPercentage = Math.Clamp(Convert.ToDecimal(solarTable.Rows[0]["BatteryPercentage"]), 0m, 100m);
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new EnergyReportProgress(
                    11,
                    EnergyOperationState.Processing,
                    "Loading Devices",
                    "Querying user rooms and connected smart devices..."));

                // Stage 2: Load Devices & Energy Readings asynchronously
                using DataTable devicesTable = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT D.DeviceID, D.DeviceName, D.DeviceType, D.IsOn, D.IsOnline, R.RoomID, R.RoomName
                      FROM dbo.Devices D
                      INNER JOIN dbo.Rooms R ON D.RoomID = R.RoomID
                      WHERE R.UserID = @UserID
                      ORDER BY R.RoomName, D.DeviceName;",
                    cancellationToken,
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId }).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new EnergyReportProgress(
                    15,
                    EnergyOperationState.Processing,
                    "Loading Energy Readings",
                    $"Fetching recorded energy readings ({periodLabel}, includes simulated usage)..."));

                bool hasSavings = await EnergySettingsService.HasRecordedSavingsAsync(cancellationToken).ConfigureAwait(false);
                string savingsColumn = hasSavings ? "E.EcoSavingsKWh" : "CAST(NULL AS decimal(16,8)) AS EcoSavingsKWh";
                string readingsSql = $"""
                    SELECT E.DeviceID, E.ReadingTime, E.EnergyKWh, {savingsColumn}
                    FROM dbo.EnergyReadings E
                    JOIN dbo.Devices D ON D.DeviceID = E.DeviceID
                    JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                    WHERE R.UserID = @UserID AND (@StartDate IS NULL OR E.ReadingTime >= @StartDate)
                        AND E.ReadingTime < @EndExclusive
                    ORDER BY E.ReadingTime;
                    """;
                SqlParameter[] readingParams =
                [
                    new("@UserID", SqlDbType.Int) { Value = userId },
                    new("@StartDate", SqlDbType.DateTime2) { Value = (object?)startDate ?? DBNull.Value },
                    new("@EndExclusive", SqlDbType.DateTime2) { Value = endExclusive }
                ];

                using DataTable readingsTable = await DatabaseHelper.ExecuteQueryAsync(
                    readingsSql,
                    cancellationToken,
                    readingParams).ConfigureAwait(false);

                decimal? previousPeriodEnergy = null;
                if (startDate.HasValue)
                {
                    object? previous = await DatabaseHelper.ExecuteScalarAsync("""
                        SELECT SUM(E.EnergyKWh) FROM dbo.EnergyReadings E
                        JOIN dbo.Devices D ON D.DeviceID = E.DeviceID
                        JOIN dbo.Rooms R ON R.RoomID = D.RoomID
                        WHERE R.UserID = @UserID AND E.ReadingTime >= @PreviousStart
                            AND E.ReadingTime < @CurrentStart;
                        """, cancellationToken,
                        new SqlParameter("@UserID", userId),
                        new SqlParameter("@PreviousStart", SqlDbType.DateTime2) { Value = startDate.Value.AddDays(-defaultDays) },
                        new SqlParameter("@CurrentStart", SqlDbType.DateTime2) { Value = startDate.Value }).ConfigureAwait(false);
                    if (previous is decimal value)
                        previousPeriodEnergy = value;
                }

                // Stage 3-5: Offload CPU-bound statistical calculation & aggregation to a background thread via Task.Run()
                EnergyReportResult result = await Task.Run(() =>
                {
                    int workerThreadId = Environment.CurrentManagedThreadId;
                    cancellationToken.ThrowIfCancellationRequested();

                    var readingsByDevice = new Dictionary<int, List<(DateTime Time, decimal KWh)>>();
                    var globalHourlyTotals = new decimal[24];
                    DateTime minReadingDate = DateTime.MaxValue;
                    DateTime maxReadingDate = DateTime.MinValue;
                    decimal ecoSavingsKWh = 0m;
                    bool hasRecordedSavings = false;
                    int totalReadings = readingsTable.Rows.Count;
                    int readingReportStep = Math.Max(1, totalReadings / 20);

                    if (totalReadings == 0)
                    {
                        progress?.Report(new EnergyReportProgress(
                            55,
                            EnergyOperationState.Processing,
                            "Processing Readings",
                            $"0 recorded readings found for {periodLabel}; evaluating configured devices on Worker Thread #{workerThreadId}..."));
                    }
                    else
                    {
                        for (int rIndex = 0; rIndex < totalReadings; rIndex++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            DataRow rRow = readingsTable.Rows[rIndex];
                            int devId = Convert.ToInt32(rRow["DeviceID"]);
                            DateTime readingTime = Convert.ToDateTime(rRow["ReadingTime"]);
                            decimal kwh = Convert.ToDecimal(rRow["EnergyKWh"]);
                            if (rRow.Field<decimal?>("EcoSavingsKWh") is decimal saved)
                            {
                                ecoSavingsKWh += saved;
                                hasRecordedSavings = true;
                            }

                            if (!readingsByDevice.TryGetValue(devId, out var list))
                            {
                                list = new List<(DateTime, decimal)>();
                                readingsByDevice[devId] = list;
                            }

                            list.Add((readingTime, kwh));
                            globalHourlyTotals[readingTime.Hour] += kwh;

                            if (readingTime.Date < minReadingDate) minReadingDate = readingTime.Date;
                            if (readingTime.Date > maxReadingDate) maxReadingDate = readingTime.Date;

                            int processedReadings = rIndex + 1;
                            if (processedReadings % readingReportStep == 0 || processedReadings == totalReadings)
                            {
                                double readingRatio = processedReadings / (double)totalReadings;
                                int pct = 15 + (int)Math.Round(readingRatio * 40.0);
                                progress?.Report(new EnergyReportProgress(
                                    Math.Min(55, pct),
                                    EnergyOperationState.Processing,
                                    "Processing Readings",
                                    $"Processed {processedReadings:N0}/{totalReadings:N0} readings ({readingRatio * 100.0:0.0}%) on Worker Thread #{workerThreadId}..."));
                            }
                        }
                    }

                    int observedDays = period == EnergyReportPeriod.AllTime && totalReadings > 0
                        ? Math.Max(1, (maxReadingDate - minReadingDate).Days + 1)
                        : Math.Max(1, defaultDays);

                    decimal grandTotalEnergy = readingsByDevice.Values.Sum(list => list.Sum(x => x.KWh));
                    int deviceCount = devicesTable.Rows.Count;
                    var deviceItems = new List<DeviceEnergyReportItem>(deviceCount);
                    int analyzedReadings = 0;

                    for (int i = 0; i < deviceCount; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        DataRow dRow = devicesTable.Rows[i];
                        int devId = Convert.ToInt32(dRow["DeviceID"]);
                        string devName = Convert.ToString(dRow["DeviceName"]) ?? "Unknown Device";
                        string roomName = Convert.ToString(dRow["RoomName"]) ?? "Unassigned";
                        string devType = Convert.ToString(dRow["DeviceType"]) ?? "Other";
                        bool isOn = Convert.ToBoolean(dRow["IsOn"]);
                        bool isOnline = Convert.ToBoolean(dRow["IsOnline"]);

                        readingsByDevice.TryGetValue(devId, out var devReadings);
                        devReadings ??= new List<(DateTime, decimal)>();

                        decimal devTotalKWh = 0m;
                        var deviceHourly = new decimal[24];
                        foreach (var reading in devReadings)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            devTotalKWh += reading.KWh;
                            deviceHourly[reading.Time.Hour] += reading.KWh;
                        }

                        analyzedReadings += devReadings.Count;

                        decimal avgDailyKWh = devTotalKWh / observedDays;
                        decimal projectedMonthlyKWh = avgDailyKWh * 30m;
                        decimal estimatedCost = devTotalKWh * electricityRate;
                        decimal co2Kg = devTotalKWh * co2Factor;
                        decimal sharePct = grandTotalEnergy > 0m
                            ? (devTotalKWh / grandTotalEnergy) * 100m
                            : 0m;

                        int peakHour = -1;
                        decimal peakHourVal = 0m;
                        for (int h = 0; h < 24; h++)
                        {
                            if (deviceHourly[h] > peakHourVal)
                            {
                                peakHourVal = deviceHourly[h];
                                peakHour = h;
                            }
                        }

                        string peakHourLabel = peakHour >= 0
                            ? DateTime.Today.AddHours(peakHour).ToString("h:00 tt", CultureInfo.InvariantCulture)
                            : "N/A";

                        string efficiencyRating = sharePct >= 30m
                            ? "High Load"
                            : sharePct >= 12m
                                ? "Moderate"
                                : "Optimal";

                        deviceItems.Add(new DeviceEnergyReportItem
                        {
                            DeviceId = devId,
                            RoomId = dRow.Field<int>("RoomID"),
                            DeviceName = devName,
                            RoomName = roomName,
                            DeviceType = devType,
                            IsOn = isOn,
                            IsOnline = isOnline,
                            ReadingsCount = devReadings.Count,
                            TotalEnergyKWh = devTotalKWh,
                            AverageDailyKWh = avgDailyKWh,
                            EstimatedCost = estimatedCost,
                            Co2EmissionsKg = co2Kg,
                            SharePercentage = sharePct,
                            PeakHourLabel = peakHourLabel,
                            ProjectedMonthlyKWh = projectedMonthlyKWh,
                            EfficiencyRating = efficiencyRating
                        });

                        double analysisRatio = totalReadings > 0
                            ? analyzedReadings / (double)totalReadings
                            : (i + 1) / (double)Math.Max(1, deviceCount);
                        int pct = 55 + (int)Math.Round(analysisRatio * 35.0);
                        progress?.Report(new EnergyReportProgress(
                            Math.Min(90, pct),
                            EnergyOperationState.Processing,
                            "Analyzing Readings",
                            totalReadings > 0
                                ? $"Analyzed {analyzedReadings:N0}/{totalReadings:N0} readings ({analysisRatio * 100.0:0.0}%) — {devName} ({roomName}) on Worker Thread #{workerThreadId}..."
                                : $"Evaluated device {i + 1}/{deviceCount}: {devName} ({roomName}) on Worker Thread #{workerThreadId}..."));
                    }

                    // Stage 4: Room aggregation & peak profiling
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new EnergyReportProgress(
                        92,
                        EnergyOperationState.Processing,
                        "Aggregating Rooms",
                        "Computing room-level energy costs, shares, and peak demand hours..."));

                    var sortedDevices = deviceItems
                        .OrderByDescending(d => d.TotalEnergyKWh)
                        .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var roomItems = sortedDevices
                        .GroupBy(d => d.RoomId)
                        .Select(g =>
                        {
                            decimal roomEnergy = g.Sum(x => x.TotalEnergyKWh);
                            return new RoomEnergyReportItem
                            {
                                RoomName = g.First().RoomName,
                                DeviceCount = g.Count(),
                                TotalEnergyKWh = roomEnergy,
                                EstimatedCost = roomEnergy * electricityRate,
                                SharePercentage = grandTotalEnergy > 0m ? (roomEnergy / grandTotalEnergy) * 100m : 0m
                            };
                        })
                        .OrderByDescending(r => r.TotalEnergyKWh)
                        .ToList();

                    // Stage 5: Projections, Solar Net Offset, and Actionable Insights
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new EnergyReportProgress(
                        96,
                        EnergyOperationState.Processing,
                        "Compiling Recommendations",
                        "Generating 30-day projections, Eco Mode savings, and efficiency insights..."));

                    int overallPeakHour = -1;
                    decimal overallPeakEnergy = 0m;
                    for (int h = 0; h < 24; h++)
                    {
                        if (globalHourlyTotals[h] > overallPeakEnergy)
                        {
                            overallPeakEnergy = globalHourlyTotals[h];
                            overallPeakHour = h;
                        }
                    }

                    string peakSummary = overallPeakHour >= 0
                        ? $"{DateTime.Today.AddHours(overallPeakHour).ToString("h:00 tt", CultureInfo.InvariantCulture)} ({overallPeakEnergy.ToString("0.00######", CultureInfo.InvariantCulture)} kWh)"
                        : "No peak recorded";

                    decimal totalCost = grandTotalEnergy * electricityRate;
                    decimal totalCo2 = grandTotalEnergy * co2Factor;
                    decimal projectedMonthlyEnergy = (grandTotalEnergy / observedDays) * 30m;
                    decimal projectedMonthlyCost = projectedMonthlyEnergy * electricityRate;
                    decimal ecoSavingsCost = ecoSavingsKWh * electricityRate;


                    string highestConsumer = sortedDevices.Count > 0 && sortedDevices[0].TotalEnergyKWh > 0m
                        ? $"{sortedDevices[0].DeviceName} ({sortedDevices[0].SharePercentage:0.0}%)"
                        : "None";

                    var insights = new List<string>();
                    if (totalReadings == 0)
                    {
                        insights.Add($"No energy readings found for {periodLabel}. Turn devices ON to let the simulator record estimated usage.");
                    }
                    else
                    {
                        insights.Add($"Analyzed {totalReadings:N0} recorded energy readings across {sortedDevices.Count} devices and {roomItems.Count} rooms ({observedDays} days).");
                        insights.Add($"Peak home demand occurs around {peakSummary}. Shifting heavy loads away from peak hours reduces strain.");

                        if (sortedDevices.Count > 0 && sortedDevices[0].TotalEnergyKWh > 0m)
                        {
                            var top = sortedDevices[0];
                            insights.Add($"Top consumer: {top.DeviceName} in {top.RoomName} using {top.TotalEnergyKWh:0.00######} kWh ({top.SharePercentage:0.0}% of total).");
                        }

                        if (roomItems.Count > 0 && roomItems[0].TotalEnergyKWh > 0m)
                        {
                            var topRoom = roomItems[0];
                            insights.Add($"Highest-usage room: {topRoom.RoomName} ({topRoom.TotalEnergyKWh:0.00######} kWh · {topRoom.EstimatedCost:F2} {currencyCode}).");
                        }

                        insights.Add($"Eco Mode is {(isEcoModeEnabled ? "on" : "off")}. " +
                            (hasRecordedSavings
                                ? $"Savings recorded for this period: {ecoSavingsKWh:0.0000####} kWh."
                                : "No historical Eco savings were recorded for this period."));

                        if (solarReadingTime.HasValue)
                            insights.Add($"Latest stored solar reading in this period: {solarGenerationKWh:0.00######} kWh " +
                                $"at {solarReadingTime:g}. Grid and battery supply are unmetered.");

                        insights.Add("Data source note: Recorded readings include simulated device estimates rather than physical hardware meter measurements.");
                    }

                    if (previousPeriodEnergy is decimal previousEnergy)
                        insights.Add($"Previous equivalent period: {previousEnergy:0.00######} kWh · " +
                            $"change: {grandTotalEnergy - previousEnergy:+0.00##;-0.00##;0} kWh.");

                    cancellationToken.ThrowIfCancellationRequested();
                    stopwatch.Stop();

                    int runNumber;
                    lock (statsLock)
                    {
                        completedReportsCount++;
                        lastGeneratedAt = DateTime.Now;
                        runNumber = completedReportsCount;
                    }

                    return new EnergyReportResult
                    {
                        GeneratedAt = DateTime.Now,
                        PeriodLabel = periodLabel,
                        CurrencyCode = currencyCode,
                        HasEnergySettings = hasEnergySettings,
                        ElectricityRate = electricityRate,
                        Co2Factor = co2Factor,
                        IsEcoModeEnabled = isEcoModeEnabled,
                        TotalReadingsAnalyzed = totalReadings,
                        TotalEnergyKWh = grandTotalEnergy,
                        TotalCost = totalCost,
                        TotalCo2Kg = totalCo2,
                        ProjectedMonthlyEnergyKWh = projectedMonthlyEnergy,
                        ProjectedMonthlyCost = projectedMonthlyCost,
                        HasRecordedEcoSavings = hasRecordedSavings,
                        EcoSavingsKWh = ecoSavingsKWh,
                        EcoSavingsCost = ecoSavingsCost,
                        SolarGenerationKWh = solarGenerationKWh,
                        BatteryPercentage = batteryPercentage,
                        SolarReadingTime = solarReadingTime,
                        PreviousPeriodEnergyKWh = previousPeriodEnergy,
                        PeakHourSummary = peakSummary,
                        HighestConsumerName = highestConsumer,
                        ElapsedDuration = stopwatch.Elapsed,
                        WorkerThreadId = workerThreadId,
                        ReportRunNumber = runNumber,
                        Devices = sortedDevices,
                        Rooms = roomItems,
                        Insights = insights
                    };
                }, cancellationToken).ConfigureAwait(false);

                progress?.Report(new EnergyReportProgress(
                    100,
                    EnergyOperationState.Completed,
                    "Completed",
                    $"Report #{result.ReportRunNumber} completed in {result.ElapsedDuration.TotalSeconds:0.00}s ({result.TotalReadingsAnalyzed:N0} readings)."));

                return result;
            }
            catch (Exception ex) when (ex is OperationCanceledException || cancellationToken.IsCancellationRequested)
            {
                lock (statsLock)
                {
                    cancelledReportsCount++;
                }

                progress?.Report(new EnergyReportProgress(
                    0,
                    EnergyOperationState.Cancelled,
                    "Cancelled",
                    "Energy report calculation was cancelled safely by the user."));

                if (ex is OperationCanceledException)
                    throw;

                throw new OperationCanceledException("Energy report calculation was cancelled.", ex, cancellationToken);
            }
            catch (Exception ex)
            {
                lock (statsLock)
                {
                    failedReportsCount++;
                }

                progress?.Report(new EnergyReportProgress(
                    0,
                    EnergyOperationState.Failed,
                    "Failed",
                    $"Report calculation failed: {ex.Message}"));

                throw;
            }
        }

        public async Task ExportReportToCsvAsync(
            EnergyReportResult report,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(report);

            string csv = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var sb = new StringBuilder();
                string Estimate(decimal number) => report.HasEnergySettings
                    ? number.ToString("0.00", CultureInfo.InvariantCulture) : "Unavailable";
                sb.AppendLine("SmartHome Energy Consumption Report");
                AppendCsvRow(sb, "Generated At", report.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                AppendCsvRow(sb, "Period", report.PeriodLabel);
                AppendCsvRow(sb, "Data Source", "Recorded database readings (includes simulated device usage)");
                AppendCsvRow(sb, "Total Energy (kWh)", report.TotalEnergyKWh.ToString("0.0000####", CultureInfo.InvariantCulture));
                AppendCsvRow(sb, $"Total Cost ({report.CurrencyCode})", Estimate(report.TotalCost));
                AppendCsvRow(sb, "CO2 Emissions (kg)", Estimate(report.TotalCo2Kg));
                AppendCsvRow(sb, $"Projected 30-Day Cost ({report.CurrencyCode})", Estimate(report.ProjectedMonthlyCost));
                AppendCsvRow(sb, "Peak Demand", report.PeakHourSummary);
                AppendCsvRow(sb, "Eco Savings (kWh)", report.HasRecordedEcoSavings ? report.EcoSavingsKWh.ToString("0.0000####", CultureInfo.InvariantCulture) : "Not recorded");
                AppendCsvRow(sb, $"Eco Savings ({report.CurrencyCode})", report.HasRecordedEcoSavings ? Estimate(report.EcoSavingsCost) : "Not recorded");
                sb.AppendLine();
                if (report.PreviousPeriodEnergyKWh is decimal previous)
                    AppendCsvRow(sb, "Previous equivalent period (kWh)", previous.ToString("0.0000####", CultureInfo.InvariantCulture));
                if (report.SolarReadingTime.HasValue)
                    AppendCsvRow(sb, "Latest solar reading in period (kWh)",
                        report.SolarGenerationKWh.ToString("0.0000####", CultureInfo.InvariantCulture));
                if (report.HasRecordedEcoSavings)
                    AppendCsvRow(sb, "Estimated avoided CO2 (kg)", Estimate(report.EcoAvoidedCo2Kg));
                sb.AppendLine("Device,Room,Type,Status,Readings,Total kWh,Avg Daily kWh,Estimated Cost,CO2 (kg),Share %,Peak Hour,Efficiency");

                foreach (var item in report.Devices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string status = !item.IsOnline ? "Offline" : item.IsOn ? "ON" : "OFF";
                    AppendCsvRow(sb,
                        item.DeviceName,
                        item.RoomName,
                        item.DeviceType,
                        status,
                        item.ReadingsCount.ToString(CultureInfo.InvariantCulture),
                        item.TotalEnergyKWh.ToString("0.0000####", CultureInfo.InvariantCulture),
                        item.AverageDailyKWh.ToString("0.0000####", CultureInfo.InvariantCulture),
                        Estimate(item.EstimatedCost),
                        Estimate(item.Co2EmissionsKg),
                        item.SharePercentage.ToString("0.0", CultureInfo.InvariantCulture),
                        item.PeakHourLabel,
                        item.EfficiencyRating);
                }

                sb.AppendLine();
                sb.AppendLine("Room,Devices,Total kWh,Estimated Cost");
                foreach (var room in report.Rooms)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AppendCsvRow(sb, room.RoomName, room.DeviceCount.ToString(CultureInfo.InvariantCulture),
                        room.TotalEnergyKWh.ToString("0.0000####", CultureInfo.InvariantCulture), Estimate(room.EstimatedCost));
                }

                return sb.ToString();
            }, cancellationToken).ConfigureAwait(false);

            await File.WriteAllTextAsync(filePath, csv, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }

        private static void AppendCsvRow(StringBuilder sb, params string[] fields)
        {
            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0)
                    sb.Append(',');
                sb.Append(EscapeCsv(fields[i]));
            }

            sb.AppendLine();
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";

            // Keep user-entered names literal when the export is opened in a spreadsheet.
            if (value.TrimStart() is ['=' or '+' or '-' or '@', ..])
                value = "'" + value;

            if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
                return $"\"{value.Replace("\"", "\"\"")}\"";

            return value;
        }
    }
}
