using System;
using System.Drawing;
using System.Windows.Forms;
using WinFormsApp2;
using WinFormsApp2.classes;

namespace Smarthome_.net9
{
    public partial class dashboard
    {
        // Shared state lock protecting concurrent reads/writes between background refresh Tasks and UI Thread
        private readonly object dashboardStateLock = new();
        private bool dashboardDisposed;
        private int refreshCycleCount;
        private int cachedTotalDevices;
        private int cachedActiveDevices;
        private DateTime? lastSyncTimestamp;

        private AutomationEngine? dashboardObservedEngine;

        private Panel? pnlAsyncMonitor;
        private Label? lblDashboardSyncStatus;
        private Label? lblDashboardSyncStats;
        private WinFormsApp2.Controls.SimpleProgressBar? pbDashboardSync;
        private Button? btnDashboardRefreshNow;
        private Button? btnDashboardCancelSync;
        private CheckBox? chkDashboardAutoSync;
        private ListBox? lstDashboardSyncFeed;

        private Font? syncHeadingFont;
        private Font? syncBoldFont;
        private Font? syncBodyFont;

        private void InitializeAsyncMonitorCard()
        {
            syncHeadingFont = new Font("Segoe UI", 11.5F, FontStyle.Bold);
            syncBoldFont = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            syncBodyFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);

            // Placed cleanly in the open center-top card slot between piclivingroom (x=30..556) and Roundpanel (x=947..)
            pnlAsyncMonitor = new WinFormsApp2.Controls.RoundedCard
            {
                Name = "pnlAsyncMonitor",
                BackColor = Color.FromArgb(26, 27, 38),
                Location = new Point(576, 96),
                Size = new Size(355, 294)
            };

            Label lblTitle = new Label
            {
                Text = "⚡ Live Sync Monitor",
                Font = syncHeadingFont,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(14, 12)
            };

            lblDashboardSyncStatus = new Label
            {
                Name = "lblDashboardSyncStatus",
                Text = "Status: Ready",
                Font = syncBoldFont,
                ForeColor = Color.FromArgb(56, 217, 245),
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(14, 40),
                Size = new Size(327, 20)
            };

            lblDashboardSyncStats = new Label
            {
                Name = "lblDashboardSyncStats",
                Text = "Cycles: 0 | Devices: 0/0 | Worker: Idle",
                Font = syncBodyFont,
                ForeColor = Color.FromArgb(185, 195, 230),
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(14, 62),
                Size = new Size(327, 18)
            };

            pbDashboardSync = new WinFormsApp2.Controls.SimpleProgressBar
            {
                Name = "pbDashboardSync",
                AccessibleName = "Dashboard refresh progress",
                Maximum = 100,
                Value = 0,
                AccessibleRole = AccessibleRole.ProgressBar,
                Location = new Point(14, 86),
                Size = new Size(327, 12)
            };

            btnDashboardRefreshNow = new Button
            {
                Name = "btnDashboardRefreshNow",
                Text = "↻ Refresh",
                Font = syncBoldFont,
                BackColor = Color.FromArgb(105, 67, 216),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(14, 106),
                Size = new Size(102, 30)
            };
            btnDashboardRefreshNow.FlatAppearance.BorderSize = 0;
            btnDashboardRefreshNow.Click += async (_, _) =>
                await RefreshDashboardAsync(includeClimateAndSecurity: true, isBackgroundTick: false);

            btnDashboardCancelSync = new Button
            {
                Name = "btnDashboardCancelSync",
                Text = "Cancel",
                Font = syncBoldFont,
                BackColor = Color.FromArgb(165, 45, 75),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Enabled = false,
                Location = new Point(124, 106),
                Size = new Size(86, 30)
            };
            btnDashboardCancelSync.FlatAppearance.BorderSize = 0;
            btnDashboardCancelSync.Click += (_, _) => CancelActiveDashboardRefresh();

            chkDashboardAutoSync = new CheckBox
            {
                Name = "chkDashboardAutoSync",
                Text = "Auto (5s)",
                Font = syncBodyFont,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Checked = true,
                AutoSize = true,
                Cursor = Cursors.Hand,
                Location = new Point(222, 112)
            };
            chkDashboardAutoSync.CheckedChanged += (_, _) => UpdateAutoRefreshTimerState();

            Label lblFeedTitle = new Label
            {
                Text = "Live Async Activity",
                Font = syncBoldFont,
                ForeColor = Color.FromArgb(150, 175, 240),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(14, 144)
            };

            lstDashboardSyncFeed = new ListBox
            {
                Name = "lstDashboardSyncFeed",
                Location = new Point(14, 164),
                Size = new Size(327, 118),
                BackColor = Color.FromArgb(16, 20, 42),
                ForeColor = Color.FromArgb(220, 228, 255),
                BorderStyle = BorderStyle.FixedSingle,
                Font = syncBodyFont,
                HorizontalScrollbar = true
            };
            lstDashboardSyncFeed.Items.Add($"[{DateTime.Now:HH:mm:ss}] Dashboard ready (async mode).");

            pnlAsyncMonitor.Controls.Add(lblTitle);
            pnlAsyncMonitor.Controls.Add(lblDashboardSyncStatus);
            pnlAsyncMonitor.Controls.Add(lblDashboardSyncStats);
            pnlAsyncMonitor.Controls.Add(pbDashboardSync);
            pnlAsyncMonitor.Controls.Add(btnDashboardRefreshNow);
            pnlAsyncMonitor.Controls.Add(btnDashboardCancelSync);
            pnlAsyncMonitor.Controls.Add(chkDashboardAutoSync);
            pnlAsyncMonitor.Controls.Add(lblFeedTitle);
            pnlAsyncMonitor.Controls.Add(lstDashboardSyncFeed);

            Controls.Add(pnlAsyncMonitor);
            // Designer controls scale with the font. Position runtime controls from their actual bounds.
            AutoScroll = true;
            Load += (_, _) =>
            {
                int gap = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 12);
                int left = Roundpanel.Left - gap - pnlAsyncMonitor.Width;
                piclivingroom.Width = Math.Max(1, left - gap - piclivingroom.Left);
                pnlAsyncMonitor.Location = new Point(left, piclivingroom.Top);
                int delta = Math.Max(0, pnlAsyncMonitor.Bottom + gap - lblDeviceOverview.Top);
                foreach (Control item in new Control[] { lblDeviceOverview, lblnodevices, txtSearchDevices, tableLayoutPanel1 })
                    item.Top += delta;
                lblnodevices.Left = lblDeviceOverview.Right + gap;
                txtSearchDevices.Left = Math.Max(lblnodevices.Right + gap, tableLayoutPanel1.Right - txtSearchDevices.Width);
            };
            UiRoundHelper.ApplyRoundedRegion(btnDashboardRefreshNow, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnDashboardCancelSync, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
        }

        internal void AttachDashboardAutomationObserver()
        {
            if (dashboardObservedEngine != null || IsDisposed || Disposing)
                return;

            if (FindForm() is main parentForm && parentForm.CurrentAutomationEngine is { } engine)
            {
                dashboardObservedEngine = engine;
                dashboardObservedEngine.ActivityLogged += DashboardObservedEngine_ActivityLogged;
                dashboardObservedEngine.StatusChanged += DashboardObservedEngine_StatusChanged;

                var recent = engine.GetRecentActivities();
                if (recent.Count > 0)
                {
                    SafeDashboardBeginInvoke(() =>
                    {
                        int start = Math.Max(0, recent.Count - 5);
                        for (int i = start; i < recent.Count; i++)
                        {
                            var entry = recent[i];
                            AppendDashboardFeed($"[{entry.Timestamp:HH:mm:ss}] [Worker #{entry.ThreadId}] {entry.Message}");
                        }
                    });
                }

                UpdateSyncStatsBanner();
            }
        }

        private void DashboardObservedEngine_ActivityLogged(object? sender, AutomationActivityEntry entry)
        {
            SafeDashboardBeginInvoke(() =>
            {
                AppendDashboardFeed($"[{entry.Timestamp:HH:mm:ss}] [Worker #{entry.ThreadId}] {entry.Message}");
            });
        }

        private void DashboardObservedEngine_StatusChanged(object? sender, AutomationStatusEventArgs e)
        {
            SafeDashboardBeginInvoke(UpdateSyncStatsBanner);
        }

        internal void NotifyBackgroundAutomationExecuted()
        {
            SafeDashboardBeginInvoke(() =>
            {
                AppendDashboardFeed($"[{DateTime.Now:HH:mm:ss}] Background automation updated devices — syncing...");
                _ = RefreshDashboardAsync(includeClimateAndSecurity: true, isBackgroundTick: true);
            });
        }

        private void UpdateSyncStatusUi(string statusText, Color color, int? progressValue = null)
        {
            SafeDashboardInvoke(() =>
            {
                if (lblDashboardSyncStatus != null && !lblDashboardSyncStatus.IsDisposed)
                {
                    lblDashboardSyncStatus.Text = $"Status: {statusText}";
                    lblDashboardSyncStatus.ForeColor = color;
                }

                if (progressValue.HasValue && pbDashboardSync != null && !pbDashboardSync.IsDisposed)
                {
                    pbDashboardSync.Value = Math.Clamp(progressValue.Value, 0, 100);
                }
            });
        }

        private void UpdateSyncStatsBanner()
        {
            int cycles;
            int active;
            int total;
            DateTime? lastSync;

            lock (dashboardStateLock)
            {
                cycles = refreshCycleCount;
                active = cachedActiveDevices;
                total = cachedTotalDevices;
                lastSync = lastSyncTimestamp;
            }

            string workerText = "Idle";
            if (dashboardObservedEngine != null)
            {
                var snap = dashboardObservedEngine.GetSnapshot();
                workerText = snap.IsRunning
                    ? $"Thread #{snap.WorkerThreadId}"
                    : snap.ActiveWorkerCount > 0
                        ? (snap.ActiveRoutineName.StartsWith("Stopping", StringComparison.OrdinalIgnoreCase)
                            ? $"Stopping ({snap.ActiveWorkerCount})"
                            : $"Active ({snap.ActiveWorkerCount})")
                        : "Stopped";
            }

            string lastTime = lastSync.HasValue ? $" · {lastSync.Value:HH:mm:ss}" : "";

            SafeDashboardBeginInvoke(() =>
            {
                if (lblDashboardSyncStats != null && !lblDashboardSyncStats.IsDisposed)
                {
                    lblDashboardSyncStats.Text =
                        $"Cycles: {cycles} | Active: {active}/{total} | Worker: {workerText}{lastTime}";
                }
            });
        }

        private void AppendDashboardFeed(string message)
        {
            if (lstDashboardSyncFeed == null || lstDashboardSyncFeed.IsDisposed)
                return;

            lstDashboardSyncFeed.Items.Add(message);
            if (lstDashboardSyncFeed.Items.Count > 80)
                lstDashboardSyncFeed.Items.RemoveAt(0);

            lstDashboardSyncFeed.TopIndex = Math.Max(0, lstDashboardSyncFeed.Items.Count - 1);
        }

        private void SetDashboardRefreshingButtons(bool refreshing)
        {
            SafeDashboardInvoke(() =>
            {
                if (btnDashboardRefreshNow != null && !btnDashboardRefreshNow.IsDisposed)
                {
                    btnDashboardRefreshNow.Enabled = !refreshing;
                    btnDashboardRefreshNow.Text = refreshing ? "Syncing..." : "↻ Refresh";
                }

                if (btnDashboardCancelSync != null && !btnDashboardCancelSync.IsDisposed)
                {
                    btnDashboardCancelSync.Enabled = refreshing;
                    btnDashboardCancelSync.Text = "Cancel";
                }
            });
        }

        /// <summary>
        /// Thread-safe synchronous UI update helper using InvokeRequired + Invoke().
        /// </summary>
        private void SafeDashboardInvoke(Action action)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    Invoke(action);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                action();
            }
        }

        /// <summary>
        /// Thread-safe asynchronous UI update helper using InvokeRequired + BeginInvoke().
        /// </summary>
        private void SafeDashboardBeginInvoke(Action action)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(action);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                action();
            }
        }

        private void DisposeAsyncMonitorCard()
        {
            if (dashboardObservedEngine != null)
            {
                dashboardObservedEngine.ActivityLogged -= DashboardObservedEngine_ActivityLogged;
                dashboardObservedEngine.StatusChanged -= DashboardObservedEngine_StatusChanged;
                dashboardObservedEngine = null;
            }

            syncHeadingFont?.Dispose();
            syncBoldFont?.Dispose();
            syncBodyFont?.Dispose();
        }
    }
}
