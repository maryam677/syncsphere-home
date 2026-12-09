using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsApp2.classes;

namespace Smarthome_.net9
{
    public partial class dashboard
    {
        private System.Windows.Forms.Timer? dashboardRefreshTimer;
        private CancellationTokenSource? dashboardRefreshCts;
        private Task? pendingRefreshCancelTask;
        private bool isRefreshingDashboard = false;
        private int refreshRunSequence;
        private bool lastSyncFailed;

        private void InitializeDashboardRefresh()
        {
            if (dashboardRefreshTimer != null)
                return;

            dashboardRefreshTimer = new System.Windows.Forms.Timer();
            dashboardRefreshTimer.Interval = 5000;
            dashboardRefreshTimer.Tick += DashboardRefreshTimer_Tick;

            VisibleChanged += Dashboard_VisibleChanged;
            Disposed += Dashboard_Disposed;

            UpdateAutoRefreshTimerState();
        }

        private void UpdateAutoRefreshTimerState()
        {
            if (dashboardRefreshTimer == null)
                return;

            bool autoEnabled = chkDashboardAutoSync?.Checked ?? true;
            if (autoEnabled && Visible && !IsDisposed && UserSession.IsLoggedIn)
            {
                dashboardRefreshTimer.Start();
            }
            else
            {
                dashboardRefreshTimer.Stop();
            }
        }

        private async void DashboardRefreshTimer_Tick(
            object? sender,
            EventArgs e)
        {
            if (IsDisposed ||
                Disposing ||
                !Visible ||
                !UserSession.IsLoggedIn)
            {
                dashboardRefreshTimer?.Stop();
                return;
            }

            await RefreshDashboardAsync(includeClimateAndSecurity: true, isBackgroundTick: true);
        }

        private void CancelActiveDashboardRefresh()
        {
            CancellationTokenSource? cts = dashboardRefreshCts;
            if (cts == null)
                return;

            try
            {
                if (cts.IsCancellationRequested)
                    return;

                if (!IsDisposed && !Disposing)
                {
                    SafeDashboardBeginInvoke(() =>
                    {
                        if (btnDashboardCancelSync != null && !btnDashboardCancelSync.IsDisposed)
                        {
                            btnDashboardCancelSync.Enabled = false;
                            btnDashboardCancelSync.Text = "Cancelling...";
                        }

                        if (isRefreshingDashboard)
                        {
                            UpdateSyncStatusUi("Cancelling sync...", Color.Orange);
                        }
                    });
                }

                pendingRefreshCancelTask = cts.CancelAsync();
            }
            catch (ObjectDisposedException) { }
        }

        private void RefreshDashboard(bool includeClimateAndSecurity)
        {
            _ = RefreshDashboardAsync(includeClimateAndSecurity, isBackgroundTick: true);
        }

        private async Task RefreshDashboardAsync(
            bool includeClimateAndSecurity,
            bool isBackgroundTick)
        {
            if (isRefreshingDashboard || IsDisposed || Disposing || !UserSession.IsLoggedIn)
                return;

            if (isBackgroundTick && !Visible)
                return;

            AttachDashboardAutomationObserver();

            CancellationTokenSource currentCts = new CancellationTokenSource();
            dashboardRefreshCts = currentCts;
            pendingRefreshCancelTask = null;
            int syncId = ++refreshRunSequence;
            CancellationToken token = currentCts.Token;

            isRefreshingDashboard = true;
            SetDashboardRefreshingButtons(true);
            UpdateSyncStatusUi("Refreshing asynchronously...", Color.FromArgb(56, 217, 245), 10);

            int totalStages = includeClimateAndSecurity ? 4 : 2;
            int completedStages = 0;

            IProgress<(int Percent, string Stage)> progress = new Progress<(int Percent, string Stage)>(update =>
            {
                if (IsDisposed || Disposing || !isRefreshingDashboard || syncId != refreshRunSequence)
                    return;

                UpdateSyncStatusUi($"In Progress — {update.Stage}", Color.FromArgb(56, 217, 245), update.Percent);
            });

            void ReportStageComplete(string stageName)
            {
                if (token.IsCancellationRequested)
                    return;

                int done = Interlocked.Increment(ref completedStages);
                int pct = Math.Clamp((int)Math.Round(done * 100.0 / totalStages), 10, 100);
                progress.Report((pct, stageName));
            }

            var stageErrors = new ConcurrentQueue<(string Stage, Exception Error)>();

            async Task RunStageAsync(string stageName, Func<Task> operation)
            {
                try
                {
                    await operation().ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    ReportStageComplete($"{stageName} synced");
                }
                catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, token))
                {
                    if (ex is OperationCanceledException)
                        throw;
                    throw new OperationCanceledException($"{stageName} sync cancelled.", ex, token);
                }
                catch (Exception ex)
                {
                    stageErrors.Enqueue((stageName, ex));
                    throw;
                }
            }

            try
            {
                Task devicesTask = RunStageAsync("Devices", () =>
                    LoadDeviceOverviewAsync(silentOnError: isBackgroundTick, token, propagateErrors: true));

                Task energyTask = RunStageAsync("Energy", () =>
                    LoadEnergyUsageAsync(silentOnError: isBackgroundTick, token, propagateErrors: true));

                Task allTasks;
                if (includeClimateAndSecurity)
                {
                    Task climateTask = RunStageAsync("Climate", () =>
                        LoadIndoorClimateAsync(silentOnError: isBackgroundTick, token, propagateErrors: true));

                    Task securityTask = RunStageAsync("Security", () =>
                        LoadSecurityStatusAsync(silentOnError: isBackgroundTick, token, propagateErrors: true));

                    allTasks = Task.WhenAll(devicesTask, energyTask, climateTask, securityTask);
                }
                else
                {
                    allTasks = Task.WhenAll(devicesTask, energyTask);
                }

                await allTasks;
                token.ThrowIfCancellationRequested();

                // Seal out any delayed progress callbacks before reporting final Synced status.
                refreshRunSequence++;

                int cycleNumber;
                lock (dashboardStateLock)
                {
                    refreshCycleCount++;
                    lastSyncTimestamp = DateTime.Now;
                    cycleNumber = refreshCycleCount;
                }

                bool recoveredFromFailure = lastSyncFailed;
                lastSyncFailed = false;

                if (!IsDisposed && !Disposing)
                {
                    UpdateSyncStatusUi($"Synced at {DateTime.Now:HH:mm:ss} (Cycle #{cycleNumber})", Color.LimeGreen, 100);
                    UpdateSyncStatsBanner();
                    if (!isBackgroundTick || cycleNumber == 1 || recoveredFromFailure)
                    {
                        string suffix = recoveredFromFailure ? "recovered and completed" : "completed";
                        SafeDashboardBeginInvoke(() =>
                            AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Async sync #{cycleNumber} {suffix}."));
                    }
                }
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, token))
            {
                refreshRunSequence++;

                if (!IsDisposed && !Disposing)
                {
                    UpdateSyncStatusUi("Cancelled — Ready to refresh", Color.Orange, 0);
                    SafeDashboardBeginInvoke(() =>
                        AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Async refresh cancelled safely."));
                }
            }
            catch (Exception ex)
            {
                refreshRunSequence++;
                lastSyncFailed = true;

                var failures = stageErrors.ToArray();
                string failedStages = failures.Length > 0
                    ? string.Join(", ", failures.Select(f => f.Stage).Distinct())
                    : "Dashboard";
                Exception primaryError = failures.Length > 0 ? failures[0].Error : ex;

                System.Diagnostics.Debug.WriteLine($"Dashboard Refresh Error ({failedStages}): {primaryError.Message}");
                if (!IsDisposed && !Disposing)
                {
                    UpdateSyncStatusUi($"Error ({failedStages}) — {primaryError.Message}", Color.IndianRed, 0);
                    UpdateSyncStatsBanner();
                    SafeDashboardBeginInvoke(() =>
                        AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Sync error ({failedStages}): {primaryError.Message}"));
                }
            }
            finally
            {
                isRefreshingDashboard = false;

                if (pendingRefreshCancelTask != null)
                {
                    try { await pendingRefreshCancelTask; } catch { }
                    pendingRefreshCancelTask = null;
                }

                if (ReferenceEquals(dashboardRefreshCts, currentCts))
                    dashboardRefreshCts = null;

                currentCts.Dispose();

                if (!IsDisposed && !Disposing)
                {
                    SetDashboardRefreshingButtons(false);
                    _ = RefreshHomeDevicesAfterNetworkUpdateAsync();
                }
            }
        }

        private void Dashboard_VisibleChanged(
            object? sender,
            EventArgs e)
        {
            if (Visible && !IsDisposed && UserSession.IsLoggedIn)
            {
                UpdateAutoRefreshTimerState();
                _ = RefreshHomeDevicesAfterNetworkUpdateAsync();
            }
            else
            {
                dashboardRefreshTimer?.Stop();
                CancelActiveDashboardRefresh();
            }
        }

        private void Dashboard_Disposed(
            object? sender,
            EventArgs e)
        {
            refreshRunSequence++;
            CancelActiveDashboardRefresh();

            if (dashboardRefreshTimer != null)
            {
                dashboardRefreshTimer.Stop();
                dashboardRefreshTimer.Tick -= DashboardRefreshTimer_Tick;
                dashboardRefreshTimer.Dispose();
                dashboardRefreshTimer = null;
            }

            DisposeAsyncMonitorCard();

            VisibleChanged -= Dashboard_VisibleChanged;
            Disposed -= Dashboard_Disposed;
        }
    }
}
