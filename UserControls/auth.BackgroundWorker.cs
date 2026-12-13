using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsApp2.classes;

namespace WinFormsApp2
{
    public partial class auth
    {
        private AutomationEngine? connectedEngine;
        private bool ownsConnectedEngine;
        private CancellationTokenSource? batchCts;
        private Task? pendingBatchCancelTask;
        private CancellationTokenSource? asyncLoadCts;
        private bool batchRunning;
        private bool togglingWorker;
        private int batchRunSequence;
        private long lastAppliedSnapshotVersion = -1;

        private Button? btnJumpWorkerMonitor;
        private Panel? pnlWorkerMonitor;
        private Label? lblWorkerThreadStatus;
        private Label? lblWorkerCounters;
        private Label? lblBatchStatus;
        private Label? lblBatchPercent;
        private WinFormsApp2.Controls.SimpleProgressBar? pbAutomationBatch;
        private Button? btnToggleWorker;
        private Button? btnRunAllRoutines;
        private Button? btnCancelBatch;
        private Button? btnAsyncReload;
        private ListBox? lstWorkerActivity;

        private Font? workerHeadingFont;
        private Font? workerBoldFont;
        private Font? workerBodyFont;

        private void InitializeBackgroundWorkerUI()
        {
            workerHeadingFont = new Font("Segoe UI", 13F, FontStyle.Bold);
            workerBoldFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            workerBodyFont = new Font("Segoe UI", 9F, FontStyle.Regular);

            // Header quick-jump button in open header gap between lblTitle and btnCreateRoutine
            btnJumpWorkerMonitor = new Button
            {
                Name = "btnJumpWorkerMonitor",
                Text = "⚡ Worker Monitor",
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = Color.FromArgb(40, 120, 160),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = workerBoldFont,
                Cursor = Cursors.Hand,
                Location = new Point(645, 35),
                Size = new Size(175, 35)
            };
            btnJumpWorkerMonitor.FlatAppearance.BorderSize = 0;
            btnJumpWorkerMonitor.Click += (_, _) =>
            {
                if (pnlWorkerMonitor != null && !IsDisposed)
                {
                    pnlContent.AutoScrollPosition = new Point(0, pnlWorkerMonitor.Top - pnlContent.AutoScrollPosition.Y);
                    pnlWorkerMonitor.Focus();
                }
            };
            pnlAutomationHeader.Controls.Add(btnJumpWorkerMonitor);
            UiRoundHelper.ApplyRoundedRegion(btnJumpWorkerMonitor, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);

            // Background Worker Monitor card below rulesPanel & pnlOverview
            pnlWorkerMonitor = new WinFormsApp2.Controls.RoundedCard
            {
                Name = "pnlWorkerMonitor",
                BackColor = Color.FromArgb(22, 29, 63),
                Location = new Point(82, 1025),
                Size = new Size(1454, 248)
            };

            Label lblMonitorTitle = new Label
            {
                Text = "Background Automation Worker & Multithreading Monitor",
                Font = workerHeadingFont,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(20, 14)
            };

            lblWorkerThreadStatus = new Label
            {
                Name = "lblWorkerThreadStatus",
                Text = "Worker Thread: Initializing...",
                Font = workerBoldFont,
                ForeColor = Color.FromArgb(56, 217, 245),
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(20, 44),
                Size = new Size(760, 22)
            };

            lblWorkerCounters = new Label
            {
                Name = "lblWorkerCounters",
                Text = "Shared Stats (lock): Cycles: 0 | Routines: 0 | Succeeded: 0 | Skipped: 0 | Failed: 0 | Queue: 0",
                Font = workerBodyFont,
                ForeColor = Color.FromArgb(185, 195, 230),
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(20, 68),
                Size = new Size(880, 22)
            };

            btnToggleWorker = new Button
            {
                Name = "btnToggleWorker",
                Text = "Stop Worker",
                Font = workerBoldFont,
                BackColor = Color.FromArgb(165, 45, 75),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(810, 14),
                Size = new Size(140, 34)
            };
            btnToggleWorker.FlatAppearance.BorderSize = 0;
            btnToggleWorker.Click += BtnToggleWorker_Click;

            btnRunAllRoutines = new Button
            {
                Name = "btnRunAllRoutines",
                Text = "▶ Run Enabled",
                Font = workerBoldFont,
                BackColor = Color.FromArgb(105, 67, 216),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(960, 14),
                Size = new Size(160, 34)
            };
            btnRunAllRoutines.FlatAppearance.BorderSize = 0;
            btnRunAllRoutines.Click += BtnRunAllRoutines_Click;

            btnCancelBatch = new Button
            {
                Name = "btnCancelBatch",
                Text = "Cancel Batch",
                Font = workerBoldFont,
                BackColor = Color.FromArgb(185, 95, 40),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Enabled = false,
                Location = new Point(1130, 14),
                Size = new Size(140, 34)
            };
            btnCancelBatch.FlatAppearance.BorderSize = 0;
            btnCancelBatch.Click += BtnCancelBatch_Click;

            btnAsyncReload = new Button
            {
                Name = "btnAsyncReload",
                Text = "↻ Async Reload",
                Font = workerBoldFont,
                BackColor = Color.FromArgb(45, 51, 93),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Location = new Point(1280, 14),
                Size = new Size(154, 34)
            };
            btnAsyncReload.FlatAppearance.BorderSize = 0;
            btnAsyncReload.Click += async (_, _) => await ReloadAutomationDataAsync();

            pbAutomationBatch = new WinFormsApp2.Controls.SimpleProgressBar
            {
                Name = "pbAutomationBatch",
                BarColor = Color.FromArgb(123, 72, 246),
                Maximum = 100,
                Value = 0,
                AccessibleRole = AccessibleRole.ProgressBar,
                Location = new Point(20, 96),
                Size = new Size(1350, 16)
            };

            lblBatchPercent = new Label
            {
                Name = "lblBatchPercent",
                Text = "0%",
                Font = workerBoldFont,
                ForeColor = Color.FromArgb(56, 217, 245),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(1375, 93),
                Size = new Size(58, 22)
            };

            lblBatchStatus = new Label
            {
                Name = "lblBatchStatus",
                Text = "Batch Status: Ready — Click '▶ Run Now' on any routine card or '▶ Run Enabled' to run in background.",
                Font = workerBodyFont,
                ForeColor = Color.Silver,
                BackColor = Color.Transparent,
                AutoEllipsis = true,
                Location = new Point(20, 118),
                Size = new Size(1414, 22)
            };

            lstWorkerActivity = new ListBox
            {
                Name = "lstWorkerActivity",
                Location = new Point(20, 144),
                Size = new Size(1414, 92),
                BackColor = Color.FromArgb(14, 19, 44),
                ForeColor = Color.FromArgb(220, 228, 255),
                BorderStyle = BorderStyle.FixedSingle,
                Font = workerBodyFont,
                HorizontalScrollbar = true
            };

            pnlWorkerMonitor.Controls.Add(lblMonitorTitle);
            pnlWorkerMonitor.Controls.Add(lblWorkerThreadStatus);
            pnlWorkerMonitor.Controls.Add(lblWorkerCounters);
            pnlWorkerMonitor.Controls.Add(btnToggleWorker);
            pnlWorkerMonitor.Controls.Add(btnRunAllRoutines);
            pnlWorkerMonitor.Controls.Add(btnCancelBatch);
            pnlWorkerMonitor.Controls.Add(btnAsyncReload);
            pnlWorkerMonitor.Controls.Add(pbAutomationBatch);
            pnlWorkerMonitor.Controls.Add(lblBatchPercent);
            pnlWorkerMonitor.Controls.Add(lblBatchStatus);
            pnlWorkerMonitor.Controls.Add(lstWorkerActivity);

            pnlContent.Controls.Add(pnlWorkerMonitor);
            pnlContent.Dock = DockStyle.Fill;
            int gap = WinFormsApp2.Controls.RoundedUIHelper.ScalePixels(this, 12);
            pnlWorkerMonitor.Location = new Point(rulesPanel.Left, Math.Max(rulesPanel.Bottom, pnlOverview.Bottom) + gap);
            void ArrangeWorker()
            {
                int width = Math.Max(620, pnlContent.ClientSize.Width - gap * 2 - SystemInformation.VerticalScrollBarWidth);
                int line = workerBodyFont.Height + 8;
                int buttonWidth = (width - 5 * gap) / 4;
                lblMonitorTitle.Text = "Automation worker";
                lblMonitorTitle.Location = new Point(gap, gap);
                int x = gap;
                foreach (var button in new[] {btnToggleWorker, btnRunAllRoutines, btnCancelBatch, btnAsyncReload})
                {
                    button.SetBounds(x, lblMonitorTitle.Bottom + gap, buttonWidth, line + 10);
                    x += buttonWidth + gap;
                }
                int row = btnToggleWorker.Bottom + gap;
                lblWorkerThreadStatus.SetBounds(gap, row, width - 2 * gap, line);
                lblWorkerCounters.SetBounds(gap, row + line, width - 2 * gap, line);
                lblBatchPercent.SetBounds(width - gap - 60, row + line * 2, 60, line);
                pbAutomationBatch.SetBounds(gap, row + line * 2 + 4, width - 2 * gap - 64, line - 8);
                lblBatchStatus.SetBounds(gap, row + line * 3, width - 2 * gap, line);
                lstWorkerActivity.SetBounds(gap, lblBatchStatus.Bottom + gap, width - gap * 2, line * 5);
                pnlWorkerMonitor.SetBounds(pnlContent.AutoScrollPosition.X + gap, Math.Max(rulesPanel.Bottom, pnlOverview.Bottom) + gap,
                    width, lstWorkerActivity.Bottom + gap);
                pnlContent.AutoScrollMinSize = new Size(0, pnlWorkerMonitor.Bottom - pnlContent.AutoScrollPosition.Y + gap);
            }
            pnlContent.SizeChanged += (_, _) => ArrangeWorker();
            ArrangeWorker();
            foreach (Button button in new[] { btnJumpWorkerMonitor, btnCreateRoutine, btnCreateRule, btnSchedule })
                button.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            void ArrangeActions()
            {
                int x = Math.Max(lblDescription.Right, lblTitle.Right) + gap;
                foreach (Button button in new[] { btnJumpWorkerMonitor, btnCreateRoutine, btnCreateRule, btnSchedule })
                {
                    button.Location = new Point(x, btnCreateRoutine.Top);
                    button.Width = Math.Max(button.Width, TextRenderer.MeasureText(button.Text, button.Font).Width + gap);
                    button.Height = btnJumpWorkerMonitor.Height;
                    x = button.Right + gap;
                }
                lblDescription.Top = lblTitle.Bottom;
                pnlAutomationHeader.Height = Math.Max(lblDescription.Bottom + 2, btnSchedule.Bottom + gap);
            }
            Load += (_, _) => ArrangeActions();
            ArrangeActions();


            UiRoundHelper.ApplyRoundedRegion(btnToggleWorker, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnRunAllRoutines, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnCancelBatch, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);
            UiRoundHelper.ApplyRoundedRegion(btnAsyncReload, WinFormsApp2.Controls.RoundedUIHelper.ButtonRadius);

            Load += Auth_Load;
            Disposed += (_, _) => DisposeBackgroundWorkerUI();
        }

        private async void Auth_Load(object? sender, EventArgs e)
        {
            if (System.ComponentModel.LicenseManager.UsageMode == System.ComponentModel.LicenseUsageMode.Designtime || DesignMode)
                return;

            AttachToAutomationEngine();
            await ReloadAutomationDataAsync();
        }

        private void AttachToAutomationEngine()
        {
            if (connectedEngine != null)
                return;

            AutomationEngine? hostEngine = (FindForm() as main)?.CurrentAutomationEngine;
            if (hostEngine != null)
            {
                connectedEngine = hostEngine;
                ownsConnectedEngine = false;
            }
            else
            {
                connectedEngine = new AutomationEngine();
                ownsConnectedEngine = true;
                if (UserSession.IsLoggedIn)
                    connectedEngine.Start();
            }

            connectedEngine.StatusChanged += Engine_StatusChanged;
            connectedEngine.ActivityLogged += Engine_ActivityLogged;
            connectedEngine.AutomationExecuted += Engine_AutomationExecuted;

            // Populate initial snapshot & recent log history on the UI thread
            AutomationEngineSnapshot snapshot = connectedEngine.GetSnapshot();
            IReadOnlyList<AutomationActivityEntry> history = connectedEngine.GetRecentActivities();

            UpdateUiSync(() =>
            {
                ApplyEngineSnapshot(snapshot, snapshot.IsRunning
                    ? $"Running on Worker Thread #{snapshot.WorkerThreadId} — {snapshot.ActiveRoutineName}"
                    : "Worker Stopped");

                if (lstWorkerActivity != null)
                {
                    lstWorkerActivity.Items.Clear();
                    foreach (var entry in history)
                    {
                        lstWorkerActivity.Items.Add(FormatActivityEntry(entry));
                    }

                    if (lstWorkerActivity.Items.Count == 0)
                        lstWorkerActivity.Items.Add($"[{DateTime.Now:HH:mm:ss}] Worker monitor attached and ready.");

                    lstWorkerActivity.TopIndex = Math.Max(0, lstWorkerActivity.Items.Count - 1);
                }
            });
        }

        private void Engine_StatusChanged(object? sender, AutomationStatusEventArgs e)
        {
            // Called from background Worker Thread -> marshal safely via InvokeRequired + BeginInvoke
            UpdateUiAsync(() => ApplyEngineSnapshot(e.Snapshot, e.StatusMessage));
        }

        private void Engine_ActivityLogged(object? sender, AutomationActivityEntry entry)
        {
            // Called from background Worker Thread -> marshal safely via InvokeRequired + BeginInvoke
            UpdateUiAsync(() =>
            {
                if (lstWorkerActivity != null && !lstWorkerActivity.IsDisposed)
                {
                    lstWorkerActivity.Items.Add(FormatActivityEntry(entry));
                    if (lstWorkerActivity.Items.Count > 120)
                        lstWorkerActivity.Items.RemoveAt(0);
                    lstWorkerActivity.TopIndex = Math.Max(0, lstWorkerActivity.Items.Count - 1);
                }

                if (lblActivity != null && !lblActivity.IsDisposed)
                {
                    lblActivity.Text = $"Recent Activity ({entry.Timestamp:HH:mm:ss}): {entry.Message}";
                }
            });
        }

        private void Engine_AutomationExecuted(object? sender, EventArgs e)
        {
            // Called from background Worker Thread -> refresh timeline & overview safely on UI thread
            UpdateUiAsync(() =>
            {
                if (lblActivity != null && !lblActivity.IsDisposed)
                {
                    lblActivity.Text = $"Recent Activity: Routine executed in background at {DateTime.Now:HH:mm:ss}";
                }

                timeline?.LoadSchedules();
            });
        }

        private void ApplyEngineSnapshot(AutomationEngineSnapshot snapshot, string statusMessage)
        {
            if (snapshot.StateVersion > 0 && snapshot.StateVersion < lastAppliedSnapshotVersion)
                return;

            if (snapshot.StateVersion > 0)
                lastAppliedSnapshotVersion = snapshot.StateVersion;

            bool anyActive = snapshot.IsRunning || snapshot.ActiveWorkerCount > 0;

            if (lblWorkerThreadStatus != null && !lblWorkerThreadStatus.IsDisposed)
            {
                bool isStopping = !snapshot.IsRunning && snapshot.ActiveWorkerCount > 0 &&
                    (snapshot.ActiveRoutineName.StartsWith("Stopping", StringComparison.OrdinalIgnoreCase) ||
                     statusMessage.StartsWith("Stop", StringComparison.OrdinalIgnoreCase));

                string statePrefix = snapshot.IsRunning
                    ? $"Running (Thread #{snapshot.WorkerThreadId})"
                    : snapshot.ActiveWorkerCount > 0
                        ? (isStopping
                            ? $"Stopping ({snapshot.ActiveWorkerCount} worker(s) active)"
                            : $"Active Workers ({snapshot.ActiveWorkerCount})")
                        : "Stopped";

                lblWorkerThreadStatus.Text = $"Worker Thread: {statePrefix} — {statusMessage}";
                lblWorkerThreadStatus.ForeColor = snapshot.IsRunning
                    ? Color.LimeGreen
                    : snapshot.ActiveWorkerCount > 0
                        ? (isStopping ? Color.Gold : Color.FromArgb(56, 217, 245))
                        : Color.Orange;
            }

            if (lblWorkerCounters != null && !lblWorkerCounters.IsDisposed)
            {
                string lastCycle = snapshot.LastCycleTime.HasValue
                    ? $" | Last Cycle: {snapshot.LastCycleTime.Value:HH:mm:ss}"
                    : "";

                lblWorkerCounters.Text =
                    $"Shared Stats (lock): Cycles: {snapshot.TotalCyclesCompleted} | " +
                    $"Routines: {snapshot.TotalRoutinesExecuted} | " +
                    $"Succeeded: {snapshot.TotalActionsSucceeded} | " +
                    $"Skipped: {snapshot.TotalActionsSkipped} | " +
                    $"Failed: {snapshot.TotalActionsFailed} | " +
                    $"Workers: {snapshot.ActiveWorkerCount} | " +
                    $"Queue: {snapshot.PendingManualRuns}{lastCycle}";
            }

            if (!togglingWorker && btnToggleWorker != null && !btnToggleWorker.IsDisposed)
            {
                btnToggleWorker.Enabled = true;
                btnToggleWorker.Text = anyActive ? "Stop Worker" : "Start Worker";
                btnToggleWorker.BackColor = anyActive
                    ? Color.FromArgb(165, 45, 75)
                    : Color.FromArgb(46, 160, 95);
            }
        }

        private async void BtnToggleWorker_Click(object? sender, EventArgs e)
        {
            if (togglingWorker || IsDisposed || Disposing)
                return;

            AttachToAutomationEngine();
            if (connectedEngine == null)
                return;

            togglingWorker = true;
            bool stopping = connectedEngine.HasActiveWorkers;

            if (btnToggleWorker != null && !btnToggleWorker.IsDisposed)
            {
                btnToggleWorker.Enabled = false;
                btnToggleWorker.Text = stopping ? "Stopping..." : "Starting...";
            }

            try
            {
                if (stopping)
                {
                    // Cancel any in-flight batch UI token too so all active workers stop together.
                    CancellationTokenSource? activeBatchCts = batchCts;
                    if (activeBatchCts != null)
                    {
                        try
                        {
                            if (!activeBatchCts.IsCancellationRequested)
                                pendingBatchCancelTask = activeBatchCts.CancelAsync();
                        }
                        catch (ObjectDisposedException) { }
                    }

                    await connectedEngine.StopAsync();
                }
                else
                {
                    if (!UserSession.IsLoggedIn)
                    {
                        MessageBox.Show("Please log in first to start the background worker.", "Automation Worker",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    connectedEngine.Start();
                }
            }
            finally
            {
                togglingWorker = false;
                if (!IsDisposed && !Disposing && connectedEngine != null)
                {
                    AutomationEngineSnapshot snap = connectedEngine.GetSnapshot();
                    string finalStatus = snap.IsRunning
                        ? $"Running on Worker Thread #{snap.WorkerThreadId}"
                        : snap.ActiveWorkerCount > 0
                            ? $"Stop requested — {snap.ActiveWorkerCount} worker(s) still finishing in background"
                            : "Stopped by user";
                    ApplyEngineSnapshot(snap, finalStatus);
                }
            }
        }

        private void RunSingleRoutineInBackground(int routineID, string routineName)
        {
            AttachToAutomationEngine();
            if (connectedEngine == null || !UserSession.IsLoggedIn)
                return;

            bool queued = connectedEngine.QueueRoutineExecution(routineID, routineName);
            if (queued)
            {
                UpdateUiSync(() =>
                {
                    if (lblBatchStatus != null && !lblBatchStatus.IsDisposed)
                    {
                        lblBatchStatus.Text = $"Queued '{routineName}' on background Worker Thread...";
                        lblBatchStatus.ForeColor = Color.FromArgb(56, 217, 245);
                    }
                });
            }
        }

        private async void BtnRunAllRoutines_Click(object? sender, EventArgs e)
        {
            if (batchRunning || IsDisposed || Disposing)
                return;

            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show("Please log in first to run routines.", "Automation",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            AttachToAutomationEngine();
            if (connectedEngine == null)
                return;

            CancellationTokenSource currentBatchCts = new CancellationTokenSource();
            batchCts = currentBatchCts;
            pendingBatchCancelTask = null;
            int runId = ++batchRunSequence;
            CancellationToken token = currentBatchCts.Token;

            SetBatchRunningState(true);
            UpdateUiSync(() =>
            {
                if (pbAutomationBatch != null) pbAutomationBatch.Value = 0;
                if (lblBatchPercent != null) lblBatchPercent.Text = "0%";
                if (lblBatchStatus != null)
                {
                    lblBatchStatus.Text = "Batch Status: In Progress — Running enabled routines in background...";
                    lblBatchStatus.ForeColor = Color.FromArgb(56, 217, 245);
                }
            });

            IProgress<AutomationBatchProgress> progress = new Progress<AutomationBatchProgress>(p =>
            {
                if (IsDisposed || Disposing || !batchRunning || runId != batchRunSequence)
                    return;

                UpdateUiSync(() =>
                {
                    if (!batchRunning || runId != batchRunSequence)
                        return;

                    int pct = Math.Clamp(p.Percentage, 0, 100);
                    if (pbAutomationBatch != null) pbAutomationBatch.Value = pct;
                    if (lblBatchPercent != null) lblBatchPercent.Text = $"{pct}%";
                    if (lblBatchStatus != null)
                    {
                        lblBatchStatus.Text = $"Batch Status: {p.Status} — {p.DetailMessage}";
                        lblBatchStatus.ForeColor = p.Status == "Completed"
                            ? Color.LimeGreen
                            : Color.FromArgb(56, 217, 245);
                    }
                });
            });

            try
            {
                AutomationBatchResult result = await connectedEngine.RunAllEnabledRoutinesAsync(
                    UserSession.UserID,
                    progress,
                    token);

                if (IsDisposed || Disposing)
                    return;

                batchRunSequence++;
                UpdateUiSync(() =>
                {
                    if (pbAutomationBatch != null) pbAutomationBatch.Value = 100;
                    if (lblBatchPercent != null) lblBatchPercent.Text = "100%";
                    if (lblBatchStatus != null)
                    {
                        lblBatchStatus.Text =
                            $"Batch Status: Completed — {result.RoutinesProcessed} routine(s) on Worker Thread #{result.WorkerThreadId} " +
                            $"(Success: {result.SucceededActions}, Skipped: {result.SkippedActions}, Failed: {result.FailedActions}) in {result.Duration.TotalSeconds:0.00}s.";
                        lblBatchStatus.ForeColor = Color.LimeGreen;
                    }

                    ApplyEngineSnapshot(connectedEngine.GetSnapshot(), "Batch run completed");
                });
            }
            catch (OperationCanceledException)
            {
                batchRunSequence++;
                if (!IsDisposed && !Disposing)
                {
                    UpdateUiSync(() =>
                    {
                        if (pbAutomationBatch != null) pbAutomationBatch.Value = 0;
                        if (lblBatchPercent != null) lblBatchPercent.Text = "0%";
                        if (lblBatchStatus != null)
                        {
                            lblBatchStatus.Text = "Batch Status: Cancelled — Background routine batch stopped safely. Ready to restart.";
                            lblBatchStatus.ForeColor = Color.Orange;
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                batchRunSequence++;
                if (!IsDisposed && !Disposing)
                {
                    UpdateUiSync(() =>
                    {
                        if (pbAutomationBatch != null) pbAutomationBatch.Value = 0;
                        if (lblBatchPercent != null) lblBatchPercent.Text = "0%";
                        if (lblBatchStatus != null)
                        {
                            lblBatchStatus.Text = $"Batch Status: Failed — {ex.Message}";
                            lblBatchStatus.ForeColor = Color.IndianRed;
                        }
                    });

                    MessageBox.Show(
                        "Unable to run background automation batch:\n" + ex.Message,
                        "Automation Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (pendingBatchCancelTask != null)
                {
                    try { await pendingBatchCancelTask; } catch { }
                    pendingBatchCancelTask = null;
                }

                if (ReferenceEquals(batchCts, currentBatchCts))
                    batchCts = null;

                currentBatchCts.Dispose();

                if (!IsDisposed && !Disposing)
                {
                    SetBatchRunningState(false);
                    if (connectedEngine != null)
                    {
                        var snap = connectedEngine.GetSnapshot();
                        string statusText = snap.IsRunning
                            ? $"Running on Worker Thread #{snap.WorkerThreadId}"
                            : snap.ActiveWorkerCount > 0
                                ? $"Stop requested — {snap.ActiveWorkerCount} worker(s) still finishing..."
                                : "Worker Stopped";
                        ApplyEngineSnapshot(snap, statusText);
                    }
                }
            }
        }

        private void BtnCancelBatch_Click(object? sender, EventArgs e)
        {
            CancellationTokenSource? cts = batchCts;
            if (cts == null)
                return;

            try
            {
                if (cts.IsCancellationRequested)
                    return;

                if (btnCancelBatch != null)
                {
                    btnCancelBatch.Enabled = false;
                    btnCancelBatch.Text = "Cancelling...";
                }

                pendingBatchCancelTask = cts.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // Already completed and disposed.
            }
        }

        private void SetBatchRunningState(bool running)
        {
            batchRunning = running;
            UpdateUiSync(() =>
            {
                if (btnRunAllRoutines != null && !btnRunAllRoutines.IsDisposed)
                {
                    btnRunAllRoutines.Enabled = !running;
                    btnRunAllRoutines.Text = running ? "Running..." : "▶ Run Enabled";
                }

                if (btnCancelBatch != null && !btnCancelBatch.IsDisposed)
                {
                    btnCancelBatch.Enabled = running;
                    btnCancelBatch.Text = "Cancel Batch";
                }
            });
        }

        private async Task ReloadAutomationDataAsync()
        {
            if (IsDisposed || Disposing || !UserSession.IsLoggedIn)
                return;

            CancellationTokenSource? previousLoadCts = asyncLoadCts;
            if (previousLoadCts != null)
            {
                try { previousLoadCts.Cancel(); }
                catch (ObjectDisposedException) { }
            }

            CancellationTokenSource currentLoadCts = new CancellationTokenSource();
            asyncLoadCts = currentLoadCts;
            CancellationToken token = currentLoadCts.Token;

            if (btnAsyncReload != null && !btnAsyncReload.IsDisposed)
            {
                btnAsyncReload.Enabled = false;
                btnAsyncReload.Text = "Loading...";
            }

            try
            {
                await Task.WhenAll(
                    LoadRoutinesAsync(token),
                    LoadRulesAsync(token),
                    LoadTriggersAsync(token),
                    timeline != null ? timeline.LoadSchedulesAsync(token) : Task.CompletedTask);
            }
            catch (OperationCanceledException)
            {
                // Newer reload or control disposal cancelled this load cleanly.
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    ShowDatabaseError("Unable to reload automation data asynchronously: " + ex.Message);
                }
            }
            finally
            {
                if (ReferenceEquals(asyncLoadCts, currentLoadCts))
                    asyncLoadCts = null;

                currentLoadCts.Dispose();

                if (!IsDisposed && !Disposing && btnAsyncReload != null && !btnAsyncReload.IsDisposed)
                {
                    btnAsyncReload.Enabled = true;
                    btnAsyncReload.Text = "↻ Async Reload";
                }
            }
        }

        private static string FormatActivityEntry(AutomationActivityEntry entry)
        {
            return $"[{entry.Timestamp:HH:mm:ss}] [Thread #{entry.ThreadId}] [{entry.Category}] {entry.Message}";
        }

        /// <summary>
        /// Thread-safe asynchronous UI update using InvokeRequired + BeginInvoke (non-blocking for worker threads).
        /// </summary>
        private void UpdateUiAsync(Action updateAction)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(updateAction);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                updateAction();
            }
        }

        /// <summary>
        /// Thread-safe synchronous UI update using InvokeRequired + Invoke when deterministic completion is required.
        /// </summary>
        private void UpdateUiSync(Action updateAction)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                    return;

                try
                {
                    Invoke(updateAction);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                updateAction();
            }
        }

        private void DisposeBackgroundWorkerUI()
        {
            batchRunSequence++;

            CancellationTokenSource? activeBatchCts = batchCts;
            if (activeBatchCts != null)
            {
                try
                {
                    activeBatchCts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }

            CancellationTokenSource? activeLoadCts = asyncLoadCts;
            if (activeLoadCts != null)
            {
                try
                {
                    activeLoadCts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }

            if (connectedEngine != null)
            {
                connectedEngine.StatusChanged -= Engine_StatusChanged;
                connectedEngine.ActivityLogged -= Engine_ActivityLogged;
                connectedEngine.AutomationExecuted -= Engine_AutomationExecuted;

                if (ownsConnectedEngine)
                {
                    connectedEngine.Dispose();
                }

                connectedEngine = null;
                ownsConnectedEngine = false;
            }

            workerHeadingFont?.Dispose();
            workerBoldFont?.Dispose();
            workerBodyFont?.Dispose();
            rulesData.Dispose();
        }
    }
}
