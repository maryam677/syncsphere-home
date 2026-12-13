using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace WinFormsApp2.classes
{
    public sealed record AutomationEngineSnapshot(
        bool IsRunning,
        int WorkerThreadId,
        int TotalCyclesCompleted,
        int TotalRoutinesExecuted,
        int TotalActionsSucceeded,
        int TotalActionsSkipped,
        int TotalActionsFailed,
        int PendingManualRuns,
        string ActiveRoutineName,
        DateTime? LastCycleTime,
        int ActiveWorkerCount = 0,
        long StateVersion = 0);

    public sealed record AutomationActivityEntry(
        DateTime Timestamp,
        int ThreadId,
        string Category,
        string Message);

    public sealed record AutomationBatchProgress(
        int Percentage,
        string Status,
        string CurrentRoutineName,
        int CompletedRoutines,
        int TotalRoutines,
        int SucceededActions,
        int SkippedActions,
        int FailedActions,
        string DetailMessage);

    public sealed record AutomationBatchResult(
        int RoutinesProcessed,
        int SucceededActions,
        int SkippedActions,
        int FailedActions,
        int WorkerThreadId,
        TimeSpan Duration);

    public sealed class AutomationStatusEventArgs : EventArgs
    {
        public AutomationEngineSnapshot Snapshot { get; }
        public string StatusMessage { get; }

        public AutomationStatusEventArgs(AutomationEngineSnapshot snapshot, string statusMessage)
        {
            Snapshot = snapshot;
            StatusMessage = statusMessage;
        }
    }

    /// <summary>
    /// Background multithreaded automation engine using an explicit Worker Thread (Thread + Thread.Start),
    /// lock-based synchronization for shared runtime counters/logs/queues, Task-based batch execution
    /// with IProgress&lt;T&gt; and CancellationToken, and safe graceful shutdown.
    /// </summary>
    public sealed class AutomationEngine : IDisposable
    {
        private const int PollIntervalMs = 5000;
        private const int MaxActivityLogEntries = 120;

        private sealed record ManualRoutineRequest(int UserId, int RoutineId, string RoutineName);

        // Dedicated locks protecting lifecycle transitions and shared runtime state against race conditions
        private readonly object lifecycleLock = new();
        private readonly object stateLock = new();

        private readonly AutoResetEvent wakeSignal = new(false);
        private readonly List<AutomationActivityEntry> recentActivities = new();
        private readonly Queue<ManualRoutineRequest> manualQueue = new();
        private readonly List<Thread> activeWorkerThreads = new();
        private readonly List<Task> activeBatchTasks = new();

        private Thread? workerThread;
        private CancellationTokenSource? activeWorkCts;
        private CancellationTokenSource? workerCts;
        private Task? pendingStopCleanupTask;
        private bool isEngineRunning;
        private bool isDisposed;
        private DateTime lastCheck;

        // Shared counters protected exclusively via lock(stateLock)
        private int workerThreadId;
        private int activeWorkerCount;
        private long stateVersion;
        private int totalCyclesCompleted;
        private int totalRoutinesExecuted;
        private int totalActionsSucceeded;
        private int totalActionsSkipped;
        private int totalActionsFailed;
        private string activeRoutineName = "Idle";
        private DateTime? lastCycleTime;

        public event EventHandler? AutomationExecuted;
        public event EventHandler<AutomationStatusEventArgs>? StatusChanged;
        public event EventHandler<AutomationActivityEntry>? ActivityLogged;

        public bool IsRunning
        {
            get
            {
                lock (stateLock)
                {
                    return isEngineRunning;
                }
            }
        }

        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public AutomationEngine()
        {
            lastCheck = DateTime.Now;
        }

        // ==========================================
        // THREAD-SAFE SNAPSHOTS (LOCK-PROTECTED)
        // ==========================================

        public AutomationEngineSnapshot GetSnapshot()
        {
            lock (stateLock)
            {
                return new AutomationEngineSnapshot(
                    isEngineRunning,
                    workerThreadId,
                    totalCyclesCompleted,
                    totalRoutinesExecuted,
                    totalActionsSucceeded,
                    totalActionsSkipped,
                    totalActionsFailed,
                    manualQueue.Count,
                    activeRoutineName,
                    lastCycleTime,
                    activeWorkerCount,
                    stateVersion);
            }
        }

        public bool HasActiveWorkers
        {
            get
            {
                lock (stateLock)
                {
                    return isEngineRunning || activeWorkerCount > 0;
                }
            }
        }

        public IReadOnlyList<AutomationActivityEntry> GetRecentActivities()
        {
            lock (stateLock)
            {
                return recentActivities.ToArray();
            }
        }

        private CancellationToken EnsureActiveWorkTokenLocked()
        {
            if (activeWorkCts == null || activeWorkCts.IsCancellationRequested)
            {
                activeWorkCts = new CancellationTokenSource();
            }

            return activeWorkCts.Token;
        }

        // ==========================================
        // START WORKER THREAD (Thread + Thread.Start)
        // ==========================================

        public void Start()
        {
            Task? cleanupToWait;
            lock (lifecycleLock)
            {
                cleanupToWait = pendingStopCleanupTask;
            }

            if (cleanupToWait != null && !cleanupToWait.IsCompleted && SynchronizationContext.Current == null)
            {
                try
                {
                    cleanupToWait.Wait(TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // Ignore wait errors from prior shutdown cleanup.
                }
            }

            int startedThreadId;

            lock (lifecycleLock)
            {
                if (isDisposed || !UserSession.IsLoggedIn || isEngineRunning)
                    return;

                CancellationToken masterToken = EnsureActiveWorkTokenLocked();
                CancellationTokenSource loopCts = CancellationTokenSource.CreateLinkedTokenSource(masterToken);
                workerCts = loopCts;
                CancellationToken token = loopCts.Token;
                lastCheck = DateTime.Now;

                Thread thread = new Thread(() => WorkerLoop(token, loopCts))
                {
                    Name = "AutomationEngineWorker",
                    IsBackground = true
                };

                workerThread = thread;
                activeWorkerThreads.Add(thread);

                lock (stateLock)
                {
                    isEngineRunning = true;
                    activeWorkerCount++;
                    workerThreadId = thread.ManagedThreadId;
                    activeRoutineName = "Monitoring Schedules";
                    stateVersion++;
                    startedThreadId = workerThreadId;
                }

                thread.Start();
            }

            RecordActivity("Engine", $"Background Worker Thread #{startedThreadId} started (5s schedule interval).");
            RaiseStatusChanged($"Running on Worker Thread #{startedThreadId}");
        }

        // ==========================================
        // STOP ALL ACTIVE WORKER THREADS SAFELY
        // ==========================================

        public void Stop()
        {
            StopCore(waitForWorkers: SynchronizationContext.Current == null, waitTimeout: TimeSpan.FromSeconds(5));
        }

        public Task StopAsync()
        {
            return Task.Run(() => StopCore(waitForWorkers: true, waitTimeout: TimeSpan.FromSeconds(5)));
        }

        private void StopCore(bool waitForWorkers, TimeSpan waitTimeout)
        {
            CancellationTokenSource? masterCtsToCancel;
            CancellationTokenSource? workerCtsToCancel;
            Thread[] threadsToWait;
            Task[] tasksToWait;
            bool hadWork;

            lock (lifecycleLock)
            {
                masterCtsToCancel = activeWorkCts;
                workerCtsToCancel = workerCts;
                activeWorkCts = null;
                workerCts = null;
                workerThread = null;

                threadsToWait = activeWorkerThreads.ToArray();
                tasksToWait = activeBatchTasks.ToArray();

                lock (stateLock)
                {
                    hadWork = isEngineRunning || activeWorkerCount > 0 || manualQueue.Count > 0;
                    isEngineRunning = false;
                    manualQueue.Clear();
                    activeRoutineName = hadWork ? "Stopping..." : "Stopped";
                    stateVersion++;
                }
            }

            // Signal cancellation immediately to ALL active workers (scheduler, on-demand manual workers, batch tasks, and in-flight SQL commands)
            SafeCancelCts(masterCtsToCancel);
            SafeCancelCts(workerCtsToCancel);

            try
            {
                wakeSignal.Set();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed during shutdown.
            }

            if (waitForWorkers)
            {
                bool allExited = WaitForWorkersToExit(threadsToWait, tasksToWait, waitTimeout);
                int unfinishedHandles = CountUnfinishedWorkers(threadsToWait, tasksToWait);
                int remainingWorkers;
                bool allStoppedCleanly;

                lock (stateLock)
                {
                    remainingWorkers = Math.Max(unfinishedHandles, activeWorkerCount);
                    allStoppedCleanly = allExited && remainingWorkers == 0;

                    if (!isEngineRunning)
                    {
                        activeRoutineName = allStoppedCleanly
                            ? "Stopped"
                            : $"Stopping ({remainingWorkers} worker(s) finishing)...";
                        stateVersion++;
                    }
                }

                if (allStoppedCleanly)
                {
                    SafeDisposeCts(masterCtsToCancel);

                    if (hadWork)
                    {
                        RecordActivity("Engine", "All active automation workers stopped safely.");
                        RaiseStatusChanged("Worker Stopped");
                    }
                }
                else
                {
                    if (hadWork)
                    {
                        RecordActivity(
                            "Engine",
                            $"Stop requested — cancellation signaled, but {remainingWorkers} worker(s) are still finishing in background.");
                        RaiseStatusChanged($"Stop requested — {remainingWorkers} worker(s) still finishing");
                    }

                    // Keep masterCts alive until lingering workers exit, then clean up and announce completion.
                    Task cleanupTask = Task.Run(() =>
                        CompleteLingeringStopCleanup(threadsToWait, tasksToWait, masterCtsToCancel, TimeSpan.FromSeconds(15)));

                    lock (lifecycleLock)
                    {
                        pendingStopCleanupTask = cleanupTask;
                    }
                }
            }
            else
            {
                int unfinishedHandles = CountUnfinishedWorkers(threadsToWait, tasksToWait);
                int remainingWorkers;

                lock (stateLock)
                {
                    remainingWorkers = Math.Max(unfinishedHandles, activeWorkerCount);
                    if (!isEngineRunning)
                    {
                        activeRoutineName = remainingWorkers == 0
                            ? "Stopped"
                            : $"Stopping ({remainingWorkers} worker(s) finishing)...";
                        stateVersion++;
                    }
                }

                if (remainingWorkers == 0)
                {
                    SafeDisposeCts(masterCtsToCancel);

                    if (hadWork)
                    {
                        RecordActivity("Engine", "All active automation workers stopped safely.");
                        RaiseStatusChanged("Worker Stopped");
                    }
                }
                else
                {
                    if (hadWork)
                    {
                        RecordActivity(
                            "Engine",
                            $"Stop requested — cancellation signaled to {remainingWorkers} active worker(s); waiting for graceful exit...");
                        RaiseStatusChanged($"Stop requested — {remainingWorkers} worker(s) still finishing");
                    }

                    // Never dispose masterCtsToCancel while any worker thread is still alive; wait and clean up asynchronously.
                    Task cleanupTask = Task.Run(() =>
                        CompleteLingeringStopCleanup(threadsToWait, tasksToWait, masterCtsToCancel, waitTimeout));

                    lock (lifecycleLock)
                    {
                        pendingStopCleanupTask = cleanupTask;
                    }
                }
            }
        }

        private void CompleteLingeringStopCleanup(
            Thread[] threadsToWait,
            Task[] tasksToWait,
            CancellationTokenSource? masterCtsToCancel,
            TimeSpan waitTimeout)
        {
            bool allExited = WaitForWorkersToExit(threadsToWait, tasksToWait, waitTimeout);
            int unfinishedHandles = CountUnfinishedWorkers(threadsToWait, tasksToWait);
            int remainingWorkers;
            bool shouldNotifyStopped = false;
            bool shouldNotifyStillStopping = false;

            lock (stateLock)
            {
                remainingWorkers = Math.Max(unfinishedHandles, activeWorkerCount);
                if (!isEngineRunning)
                {
                    if (allExited && remainingWorkers == 0)
                    {
                        activeRoutineName = "Stopped";
                        stateVersion++;
                        shouldNotifyStopped = true;
                    }
                    else
                    {
                        activeRoutineName = $"Stopping ({Math.Max(1, remainingWorkers)} worker(s) finishing)...";
                        stateVersion++;
                        shouldNotifyStillStopping = true;
                    }
                }
            }

            if (allExited && remainingWorkers == 0)
            {
                SafeDisposeCts(masterCtsToCancel);

                if (shouldNotifyStopped && !isDisposed)
                {
                    RecordActivity("Engine", "All remaining automation workers finished stopping safely.");
                    RaiseStatusChanged("Worker Stopped");
                }
            }
            else if (shouldNotifyStillStopping && !isDisposed)
            {
                int count = Math.Max(1, remainingWorkers);
                RecordActivity(
                    "Engine",
                    $"Stop wait timed out — {count} worker(s) are still shutting down in background.");
                RaiseStatusChanged($"Stop requested — {count} worker(s) still finishing");
            }
        }

        private static int CountUnfinishedWorkers(Thread[] threads, Task[] tasks)
        {
            int currentThreadId = Thread.CurrentThread.ManagedThreadId;
            int remaining = 0;

            foreach (Thread thread in threads)
            {
                if (thread.IsAlive && thread.ManagedThreadId != currentThreadId)
                    remaining++;
            }

            foreach (Task task in tasks)
            {
                if (!task.IsCompleted)
                    remaining++;
            }

            return remaining;
        }

        private static bool WaitForWorkersToExit(Thread[] threads, Task[] tasks, TimeSpan timeout)
        {
            Stopwatch sw = Stopwatch.StartNew();
            bool allExited = true;
            int currentThreadId = Thread.CurrentThread.ManagedThreadId;

            foreach (Thread thread in threads)
            {
                if (!thread.IsAlive || thread.ManagedThreadId == currentThreadId)
                    continue;

                TimeSpan remaining = timeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    allExited = false;
                    break;
                }

                if (!thread.Join(remaining))
                {
                    allExited = false;
                }
            }

            if (tasks.Length > 0)
            {
                TimeSpan remaining = timeout - sw.Elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    try
                    {
                        if (!Task.WaitAll(tasks, remaining))
                        {
                            allExited = false;
                        }
                    }
                    catch (AggregateException)
                    {
                        // Expected when cancelled batch tasks throw OperationCanceledException.
                    }
                }
                else
                {
                    foreach (Task task in tasks)
                    {
                        if (!task.IsCompleted)
                        {
                            allExited = false;
                            break;
                        }
                    }
                }
            }

            return allExited;
        }

        private static void SafeCancelCts(CancellationTokenSource? cts)
        {
            if (cts == null)
                return;

            try
            {
                if (!cts.IsCancellationRequested)
                    cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed cleanly.
            }
        }

        private static void SafeDisposeCts(CancellationTokenSource? cts)
        {
            if (cts == null)
                return;

            try
            {
                cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed cleanly.
            }
        }

        // ==========================================
        // QUEUE MANUAL ROUTINE ON WORKER THREAD
        // ==========================================

        public bool QueueRoutineExecution(int routineId, string routineName)
        {
            if (!UserSession.IsLoggedIn)
                return false;

            int userId = UserSession.UserID;
            string safeName = string.IsNullOrWhiteSpace(routineName) ? $"Routine #{routineId}" : routineName.Trim();
            bool spawnOnDemand = false;

            lock (lifecycleLock)
            {
                if (isDisposed || !UserSession.IsLoggedIn)
                    return false;

                lock (stateLock)
                {
                    manualQueue.Enqueue(new ManualRoutineRequest(userId, routineId, safeName));
                    stateVersion++;
                }

                if (!isEngineRunning)
                {
                    spawnOnDemand = true;
                    CancellationToken masterToken = EnsureActiveWorkTokenLocked();
                    CancellationTokenSource manualCts = CancellationTokenSource.CreateLinkedTokenSource(masterToken);
                    CancellationToken manualToken = manualCts.Token;

                    Thread onDemandWorker = new Thread(() =>
                    {
                        try
                        {
                            ProcessManualQueue(manualToken);
                        }
                        catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, manualToken))
                        {
                            RecordActivity("Manual Run", $"On-demand worker for '{safeName}' stopped safely.");
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("On-demand routine worker failed: " + ex.Message);
                            RecordActivity("Error", $"On-demand worker error: {ex.Message}");
                        }
                        finally
                        {
                            lock (lifecycleLock)
                            {
                                activeWorkerThreads.Remove(Thread.CurrentThread);
                                lock (stateLock)
                                {
                                    activeWorkerCount = Math.Max(0, activeWorkerCount - 1);
                                    if (!isEngineRunning && activeWorkerCount == 0)
                                    {
                                        activeRoutineName = "Stopped";
                                    }
                                    stateVersion++;
                                }
                            }

                            SafeDisposeCts(manualCts);

                            if (!isDisposed)
                            {
                                var snap = GetSnapshot();
                                RaiseStatusChanged(snap.IsRunning
                                    ? $"Monitoring (Thread #{snap.WorkerThreadId})"
                                    : snap.ActiveWorkerCount > 0
                                        ? $"Active Workers: {snap.ActiveWorkerCount}"
                                        : "Worker Stopped");
                            }
                        }
                    })
                    {
                        Name = $"AutomationManualWorker_{routineId}",
                        IsBackground = true
                    };

                    activeWorkerThreads.Add(onDemandWorker);
                    lock (stateLock)
                    {
                        activeWorkerCount++;
                        stateVersion++;
                    }

                    onDemandWorker.Start();
                }
            }

            RecordActivity("Queue", $"Queued '{safeName}' for background worker execution.");

            if (!spawnOnDemand)
            {
                try
                {
                    wakeSignal.Set();
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }

            RaiseStatusChanged($"Queued '{safeName}'");
            return true;
        }

        // ==========================================
        // RUN ALL ENABLED ROUTINES ASYNC (BATCH)
        // ==========================================

        public Task<AutomationBatchResult> RunAllEnabledRoutinesAsync(
            int userId,
            IProgress<AutomationBatchProgress>? progress,
            CancellationToken cancellationToken)
        {
            if (userId <= 0)
                throw new InvalidOperationException("Please log in to run automation routines.");

            CancellationTokenSource linkedCts;
            TaskCompletionSource<bool> registeredGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (lifecycleLock)
            {
                if (isDisposed)
                    throw new OperationCanceledException("Automation engine has been disposed.", cancellationToken);

                CancellationToken masterToken = EnsureActiveWorkTokenLocked();
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, masterToken);

                lock (stateLock)
                {
                    activeWorkerCount++;
                    stateVersion++;
                }
            }

            Task<AutomationBatchResult>? batchTask = null;
            batchTask = RunAllEnabledRoutinesCoreAsync(userId, progress, linkedCts, () => batchTask, registeredGate.Task);

            lock (lifecycleLock)
            {
                if (!batchTask.IsCompleted)
                {
                    activeBatchTasks.Add(batchTask);
                }
            }

            registeredGate.TrySetResult(true);
            return batchTask;
        }

        private async Task<AutomationBatchResult> RunAllEnabledRoutinesCoreAsync(
            int userId,
            IProgress<AutomationBatchProgress>? progress,
            CancellationTokenSource linkedCts,
            Func<Task?> selfAccessor,
            Task registeredTask)
        {
            CancellationToken cancellationToken = linkedCts.Token;
            var stopwatch = Stopwatch.StartNew();

            try
            {
                await registeredTask.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new AutomationBatchProgress(
                    5,
                    "In Progress",
                    "Loading Routines",
                    0,
                    0,
                    0,
                    0,
                    0,
                    "Loading enabled automation routines from database..."));

                using DataTable routinesTable = await DatabaseHelper.ExecuteQueryAsync(
                    @"SELECT RoutineID, RoutineName
                      FROM dbo.Routines
                      WHERE UserID = @UserID AND IsEnabled = 1
                      ORDER BY RoutineID;",
                    cancellationToken,
                    new SqlParameter("@UserID", SqlDbType.Int) { Value = userId }).ConfigureAwait(false);

                return await Task.Run(() =>
                {
                    int currentThreadId = Environment.CurrentManagedThreadId;
                    int totalRoutines = routinesTable.Rows.Count;
                    int completed = 0;
                    int batchSucceeded = 0;
                    int batchSkipped = 0;
                    int batchFailed = 0;
                    bool anyChanged = false;

                    if (totalRoutines == 0)
                    {
                        stopwatch.Stop();
                        RecordActivity("Batch", "No enabled automation routines available to execute.");
                        progress?.Report(new AutomationBatchProgress(
                            100,
                            "Completed",
                            "None",
                            0,
                            0,
                            0,
                            0,
                            0,
                            "No enabled routines found."));
                        return new AutomationBatchResult(0, 0, 0, 0, currentThreadId, stopwatch.Elapsed);
                    }

                    RecordActivity("Batch", $"Starting background batch run of {totalRoutines} enabled routine(s) on Worker Thread #{currentThreadId}.");

                    try
                    {
                        foreach (DataRow row in routinesTable.Rows)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            int routineId = Convert.ToInt32(row["RoutineID"]);
                            string routineName = Convert.ToString(row["RoutineName"]) ?? $"Routine #{routineId}";

                            SetActiveRoutine($"Batch: {routineName}");
                            int startPct = 10 + (int)Math.Round((completed / (double)totalRoutines) * 85.0);
                            progress?.Report(new AutomationBatchProgress(
                                Math.Min(95, startPct),
                                "In Progress",
                                routineName,
                                completed,
                                totalRoutines,
                                batchSucceeded,
                                batchSkipped,
                                batchFailed,
                                $"Executing '{routineName}' ({completed + 1}/{totalRoutines}) on Worker Thread #{currentThreadId}..."));

                            DateTime runAt = NormalizeTimestamp(DateTime.Now);
                            var stats = ExecuteRoutineCore(
                                userId,
                                routineId,
                                routineName,
                                scheduleID: 0,
                                scheduledAt: runAt,
                                requireScheduleEnabled: false,
                                cancellationToken: cancellationToken);

                            cancellationToken.ThrowIfCancellationRequested();

                            batchSucceeded += stats.Succeeded;
                            batchSkipped += stats.Skipped;
                            batchFailed += stats.Failed;
                            if (stats.Succeeded > 0)
                                anyChanged = true;

                            completed++;

                            int donePct = 10 + (int)Math.Round((completed / (double)totalRoutines) * 85.0);
                            progress?.Report(new AutomationBatchProgress(
                                Math.Min(95, donePct),
                                "In Progress",
                                routineName,
                                completed,
                                totalRoutines,
                                batchSucceeded,
                                batchSkipped,
                                batchFailed,
                                $"Finished '{routineName}' — Success: {stats.Succeeded}, Skipped: {stats.Skipped}, Failed: {stats.Failed}."));

                            // Cooperative cancellation pause between routines so user can observe and cancel safely
                            if (completed < totalRoutines && cancellationToken.WaitHandle.WaitOne(250))
                                cancellationToken.ThrowIfCancellationRequested();
                        }

                        cancellationToken.ThrowIfCancellationRequested();
                        stopwatch.Stop();

                        if (anyChanged && !cancellationToken.IsCancellationRequested && !isDisposed)
                        {
                            AutomationExecuted?.Invoke(this, EventArgs.Empty);
                        }

                        RecordActivity(
                            "Batch",
                            $"Batch completed ({completed} routines) — Success: {batchSucceeded}, Skipped: {batchSkipped}, Failed: {batchFailed} in {stopwatch.Elapsed.TotalSeconds:0.00}s.");

                        progress?.Report(new AutomationBatchProgress(
                            100,
                            "Completed",
                            "Completed",
                            completed,
                            totalRoutines,
                            batchSucceeded,
                            batchSkipped,
                            batchFailed,
                            $"Completed {completed} routine(s) in {stopwatch.Elapsed.TotalSeconds:0.00}s (Success: {batchSucceeded}, Skipped: {batchSkipped}, Failed: {batchFailed})."));

                        return new AutomationBatchResult(
                            completed,
                            batchSucceeded,
                            batchSkipped,
                            batchFailed,
                            currentThreadId,
                            stopwatch.Elapsed);
                    }
                    catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
                    {
                        RecordActivity("Batch", $"Batch execution cancelled safely after {completed}/{totalRoutines} routine(s).");
                        if (ex is OperationCanceledException)
                            throw;
                        throw new OperationCanceledException("Automation batch cancelled safely.", ex, cancellationToken);
                    }
                    finally
                    {
                        if (IsRunning)
                        {
                            SetActiveRoutine("Monitoring Schedules");
                        }
                    }
                }, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Task? self = selfAccessor();
                bool runningNow;
                int remainingActive;
                int mainThreadId;

                lock (lifecycleLock)
                {
                    if (self != null)
                        activeBatchTasks.Remove(self);

                    lock (stateLock)
                    {
                        activeWorkerCount = Math.Max(0, activeWorkerCount - 1);
                        runningNow = isEngineRunning;
                        remainingActive = activeWorkerCount;
                        mainThreadId = workerThreadId;

                        if (!isEngineRunning)
                        {
                            activeRoutineName = remainingActive == 0
                                ? "Stopped"
                                : $"Stopping ({remainingActive} worker(s) finishing)...";
                        }

                        stateVersion++;
                    }
                }

                SafeDisposeCts(linkedCts);

                if (!isDisposed)
                {
                    if (runningNow)
                    {
                        RaiseStatusChanged($"Monitoring (Thread #{mainThreadId})");
                    }
                    else if (remainingActive > 0)
                    {
                        RaiseStatusChanged($"Stop requested — {remainingActive} worker(s) still finishing");
                    }
                    else
                    {
                        RaiseStatusChanged("Worker Stopped");
                    }
                }
            }
        }

        // ==========================================
        // WORKER THREAD MAIN LOOP
        // ==========================================

        private void WorkerLoop(CancellationToken token, CancellationTokenSource loopCts)
        {
            int threadId = Environment.CurrentManagedThreadId;

            try
            {
                WaitHandle[] waitHandles = { wakeSignal, token.WaitHandle };

                while (!token.IsCancellationRequested && !isDisposed)
                {
                    if (!UserSession.IsLoggedIn)
                    {
                        RecordActivity("Engine", "User logged out; stopping automation worker thread.");
                        break;
                    }

                    try
                    {
                        // 1. Drain any manually queued routine runs immediately
                        ProcessManualQueue(token);

                        if (token.IsCancellationRequested || isDisposed)
                            break;

                        // 2. Check scheduled routines for the elapsed time window
                        DateTime currentTime = DateTime.Now;
                        if (currentTime < lastCheck)
                        {
                            lastCheck = currentTime;
                        }
                        else
                        {
                            int userID = UserSession.UserID;
                            bool executed = CheckScheduledRoutines(userID, lastCheck, currentTime, token);
                            if (token.IsCancellationRequested || isDisposed)
                                break;

                            lastCheck = currentTime;

                            int cycleNum;
                            lock (stateLock)
                            {
                                totalCyclesCompleted++;
                                cycleNum = totalCyclesCompleted;
                                lastCycleTime = currentTime;
                                activeRoutineName = "Monitoring Schedules";
                                stateVersion++;
                            }

                            if (executed && !token.IsCancellationRequested && !isDisposed)
                            {
                                AutomationExecuted?.Invoke(this, EventArgs.Empty);
                            }

                            if (!token.IsCancellationRequested && !isDisposed)
                            {
                                RaiseStatusChanged($"Monitoring (Thread #{threadId} · Cycle #{cycleNum})");
                            }
                        }
                    }
                    catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, token))
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested || isDisposed)
                            break;

                        Debug.WriteLine("Automation Engine Worker Error: " + ex.Message);
                        RecordActivity("Error", $"Worker cycle error: {ex.Message}");
                        RaiseStatusChanged($"Error recovered: {ex.Message}");
                    }

                    if (token.IsCancellationRequested || isDisposed)
                        break;

                    // Sleep cooperatively until PollIntervalMs expires, manual work is queued, or Stop() cancels
                    try
                    {
                        int signaledIndex = WaitHandle.WaitAny(waitHandles, PollIntervalMs);
                        if (signaledIndex == 1)
                            break; // Cancellation token signaled
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
            }
            finally
            {
                bool becameFullyStopped = false;
                int remainingAfterExit = 0;

                lock (lifecycleLock)
                {
                    activeWorkerThreads.Remove(Thread.CurrentThread);
                    lock (stateLock)
                    {
                        activeWorkerCount = Math.Max(0, activeWorkerCount - 1);
                        if (workerThreadId == threadId)
                        {
                            isEngineRunning = false;
                        }

                        remainingAfterExit = activeWorkerCount;
                        if (!isEngineRunning)
                        {
                            if (activeWorkerCount == 0)
                            {
                                activeRoutineName = "Stopped";
                                becameFullyStopped = true;
                            }
                            else
                            {
                                activeRoutineName = $"Stopping ({activeWorkerCount} worker(s) finishing)...";
                            }
                        }

                        stateVersion++;
                    }
                }

                SafeDisposeCts(loopCts);

                if (!isDisposed)
                {
                    if (becameFullyStopped)
                    {
                        RaiseStatusChanged("Worker Stopped");
                    }
                    else if (remainingAfterExit > 0 && !IsRunning)
                    {
                        RaiseStatusChanged($"Stop requested — {remainingAfterExit} worker(s) still finishing");
                    }
                }
            }
        }

        private void ProcessManualQueue(CancellationToken token)
        {
            while (!token.IsCancellationRequested && !isDisposed)
            {
                ManualRoutineRequest? next = null;
                lock (stateLock)
                {
                    if (manualQueue.Count > 0)
                        next = manualQueue.Dequeue();
                }

                if (next == null)
                    break;

                token.ThrowIfCancellationRequested();

                SetActiveRoutine($"Running: {next.RoutineName}");
                RaiseStatusChanged($"Executing '{next.RoutineName}' on Worker Thread #{Environment.CurrentManagedThreadId}...");

                try
                {
                    DateTime runAt = NormalizeTimestamp(DateTime.Now);
                    var stats = ExecuteRoutineCore(
                        next.UserId,
                        next.RoutineId,
                        next.RoutineName,
                        scheduleID: 0,
                        scheduledAt: runAt,
                        requireScheduleEnabled: false,
                        cancellationToken: token);

                    token.ThrowIfCancellationRequested();

                    if (stats.Succeeded > 0 && !token.IsCancellationRequested && !isDisposed)
                    {
                        AutomationExecuted?.Invoke(this, EventArgs.Empty);
                    }

                    RecordActivity(
                        "Manual Run",
                        $"Executed '{next.RoutineName}' — Success: {stats.Succeeded}, Skipped: {stats.Skipped}, Failed: {stats.Failed}.");
                }
                catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, token))
                {
                    if (ex is OperationCanceledException)
                        throw;
                    throw new OperationCanceledException($"Manual routine '{next.RoutineName}' cancelled safely.", ex, token);
                }
                catch (Exception ex)
                {
                    RecordActivity("Error", $"Failed executing '{next.RoutineName}': {ex.Message}");
                }
                finally
                {
                    if (!token.IsCancellationRequested && !isDisposed)
                    {
                        bool runningNow = IsRunning;
                        SetActiveRoutine(runningNow ? "Monitoring Schedules" : "Stopped");
                        RaiseStatusChanged(runningNow ? $"Monitoring (Thread #{GetSnapshot().WorkerThreadId})" : "Worker Stopped");
                    }
                }
            }
        }

        // ==========================================
        // CHECK SCHEDULED ROUTINES
        // ==========================================

        internal bool CheckScheduledRoutines(
            int userID,
            DateTime fromTime,
            DateTime toTime,
            CancellationToken cancellationToken)
        {
            bool executed = false;

            for (DateTime date = fromTime.Date; date <= toTime.Date; date = date.AddDays(1))
            {
                cancellationToken.ThrowIfCancellationRequested();

                using DataTable schedules = LoadSchedules(userID, date, cancellationToken);

                foreach (DataRow row in schedules.Rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int routineID = Convert.ToInt32(row["RoutineID"]);
                    int scheduleID = Convert.ToInt32(row["ScheduleID"]);
                    string routineName = row.Table.Columns.Contains("RoutineName")
                        ? Convert.ToString(row["RoutineName"]) ?? $"Routine #{routineID}"
                        : $"Routine #{routineID}";

                    TimeSpan startTime = (TimeSpan)row["StartTime"];
                    DateTime scheduledAt = date.Add(startTime);

                    if (scheduledAt <= fromTime || scheduledAt > toTime)
                        continue;

                    scheduledAt = NormalizeTimestamp(scheduledAt);

                    SetActiveRoutine($"Scheduled: {routineName}");
                    RaiseStatusChanged($"Running scheduled routine '{routineName}'...");

                    var stats = ExecuteRoutineCore(
                        userID,
                        routineID,
                        routineName,
                        scheduleID,
                        scheduledAt,
                        requireScheduleEnabled: true,
                        cancellationToken: cancellationToken);

                    if (stats.ExecutedAny)
                    {
                        executed = true;
                        RecordActivity(
                            "Schedule",
                            $"Scheduled routine '{routineName}' ran — Success: {stats.Succeeded}, Skipped: {stats.Skipped}, Failed: {stats.Failed}.");
                    }
                }
            }

            return executed;
        }

        // ==========================================
        // LOAD ENABLED SCHEDULES
        // ==========================================

        private DataTable LoadSchedules(int userID, DateTime date, CancellationToken cancellationToken)
        {
            string query = @"
                SELECT
                    S.ScheduleID,
                    S.RoutineID,
                    R.RoutineName,
                    S.StartTime
                FROM dbo.Schedules S
                INNER JOIN dbo.Routines R
                    ON S.RoutineID = R.RoutineID
                WHERE R.UserID = @UserID
                AND R.IsEnabled = 1
                AND S.IsEnabled = 1
                AND (S.StartDate IS NULL OR S.StartDate <= @Date)
                AND (S.EndDate IS NULL OR S.EndDate >= @Date)
                AND (
                    EXISTS (
                        SELECT 1
                        FROM dbo.ScheduleDays SD
                        WHERE SD.ScheduleID = S.ScheduleID
                          AND SD.DayOfWeek = @DayOfWeek
                    )
                    OR (
                        S.StartDate = @Date
                        AND S.EndDate = @Date
                        AND NOT EXISTS (
                            SELECT 1
                            FROM dbo.ScheduleDays SD
                            WHERE SD.ScheduleID = S.ScheduleID
                        )
                    )
                )
                ORDER BY S.StartTime, S.ScheduleID;";

            return DatabaseHelper.ExecuteQueryAsync(
                query,
                cancellationToken,
                new SqlParameter("@UserID", SqlDbType.Int) { Value = userID },
                new SqlParameter("@Date", SqlDbType.Date) { Value = date.Date },
                new SqlParameter("@DayOfWeek", SqlDbType.TinyInt) { Value = (byte)date.DayOfWeek })
                .GetAwaiter()
                .GetResult();
        }

        // ==========================================
        // EXECUTE ROUTINE ACTIONS
        // ==========================================

        private readonly record struct RoutineRunStats(bool ExecutedAny, int Succeeded, int Skipped, int Failed);

        private RoutineRunStats ExecuteRoutineCore(
            int userID,
            int routineID,
            string routineName,
            int scheduleID,
            DateTime scheduledAt,
            bool requireScheduleEnabled,
            CancellationToken cancellationToken)
        {
            bool executedAny = false;
            int succeeded = 0;
            int skipped = 0;
            int failed = 0;

            string query = requireScheduleEnabled
                ? @"SELECT A.ActionID, A.ActionType, A.ActionValue, A.DeviceID
                    FROM dbo.RoutineActions A
                    INNER JOIN dbo.Routines R ON A.RoutineID = R.RoutineID
                    WHERE A.RoutineID = @RoutineID AND R.UserID = @UserID AND R.IsEnabled = 1
                    ORDER BY A.ActionOrder, A.ActionID;"
                : @"SELECT A.ActionID, A.ActionType, A.ActionValue, A.DeviceID
                    FROM dbo.RoutineActions A
                    INNER JOIN dbo.Routines R ON A.RoutineID = R.RoutineID
                    WHERE A.RoutineID = @RoutineID AND R.UserID = @UserID
                    ORDER BY A.ActionOrder, A.ActionID;";

            using DataTable actions = DatabaseHelper.ExecuteQueryAsync(
                query,
                cancellationToken,
                new SqlParameter("@RoutineID", SqlDbType.Int) { Value = routineID },
                new SqlParameter("@UserID", SqlDbType.Int) { Value = userID })
                .GetAwaiter()
                .GetResult();

            if (actions.Rows.Count == 0)
            {
                RecordActivity("Routine", $"'{routineName}' has no configured actions to run.");
            }

            try
            {
                foreach (DataRow row in actions.Rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int actionID = Convert.ToInt32(row["ActionID"]);
                    string actionType = Convert.ToString(row["ActionType"]) ?? "";
                    string? actionValue = row["ActionValue"] == DBNull.Value ? null : Convert.ToString(row["ActionValue"]);
                    int? deviceID = row["DeviceID"] == DBNull.Value ? null : Convert.ToInt32(row["DeviceID"]);

                    string? outcome = ExecuteSingleAction(
                        userID,
                        routineID,
                        scheduleID,
                        actionID,
                        actionType,
                        deviceID,
                        actionValue,
                        scheduledAt,
                        requireScheduleEnabled,
                        cancellationToken);

                    if (outcome != null)
                    {
                        executedAny = true;
                        if (outcome.Equals("Success", StringComparison.OrdinalIgnoreCase))
                            succeeded++;
                        else if (outcome.Equals("Skipped", StringComparison.OrdinalIgnoreCase))
                            skipped++;
                        else
                            failed++;
                    }
                }
            }
            finally
            {
                if (executedAny || (actions.Rows.Count == 0 && !cancellationToken.IsCancellationRequested))
                {
                    lock (stateLock)
                    {
                        if (executedAny || actions.Rows.Count == 0)
                            totalRoutinesExecuted++;

                        totalActionsSucceeded += succeeded;
                        totalActionsSkipped += skipped;
                        totalActionsFailed += failed;
                        stateVersion++;
                    }
                }
            }

            return new RoutineRunStats(executedAny, succeeded, skipped, failed);
        }

        // ==========================================
        // EXECUTE SINGLE ACTION IN TRANSACTION
        // ==========================================

        private string? ExecuteSingleAction(
            int userID,
            int routineID,
            int scheduleID,
            int actionID,
            string actionType,
            int? deviceID,
            string? actionValue,
            DateTime scheduledAt,
            bool requireScheduleEnabled,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using SqlConnection connection = DatabaseConnection.GetConnection();
            try
            {
                connection.OpenAsync(cancellationToken).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
            {
                if (ex is OperationCanceledException)
                    throw;
                throw new OperationCanceledException("Connection open cancelled safely.", ex, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            using SqlTransaction transaction = connection.BeginTransaction(IsolationLevel.Serializable);

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (AlreadyExecuted(connection, transaction, userID, scheduleID, actionID, scheduledAt, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    transaction.Commit();
                    return null;
                }

                if (requireScheduleEnabled)
                {
                    if (!CanExecuteScheduled(connection, transaction, userID, routineID, scheduleID, actionID, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        transaction.Commit();
                        return null;
                    }
                }
                else
                {
                    if (!CanExecuteManual(connection, transaction, userID, routineID, actionID, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        transaction.Commit();
                        return null;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                AutomationActionExecutor.ExecutionResult result =
                    AutomationActionExecutor.ExecuteAction(
                        connection,
                        transaction,
                        userID,
                        actionType,
                        deviceID,
                        actionValue,
                        cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                SaveExecutionLog(
                    connection,
                    transaction,
                    userID,
                    routineID,
                    scheduleID,
                    actionID,
                    actionType,
                    scheduledAt,
                    result.Status,
                    result.AffectedDevices,
                    result.ErrorMessage,
                    cancellationToken);

                // Final cancellation check immediately before Commit so no device change persists after Stop().
                cancellationToken.ThrowIfCancellationRequested();

                transaction.Commit();
                return result.Status;
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
            {
                TryRollback(transaction);
                if (ex is OperationCanceledException)
                    throw;
                throw new OperationCanceledException("Automation action rolled back on cancellation.", ex, cancellationToken);
            }
            catch (Exception ex)
            {
                TryRollback(transaction);

                if (cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException("Automation action cancelled.", ex, cancellationToken);

                Debug.WriteLine("Action execution failed: " + ex.Message);

                SaveFailureLog(
                    userID,
                    routineID,
                    scheduleID,
                    actionID,
                    actionType,
                    scheduledAt,
                    ex.Message);

                return "Failed";
            }
        }

        private static void TryRollback(SqlTransaction transaction)
        {
            try
            {
                transaction.Rollback();
            }
            catch (Exception rollbackError)
            {
                Debug.WriteLine("Rollback failed: " + rollbackError.Message);
            }
        }

        private bool CanExecuteScheduled(
            SqlConnection connection,
            SqlTransaction transaction,
            int userID,
            int routineID,
            int scheduleID,
            int actionID,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string query = @"
                SELECT COUNT(*)
                FROM dbo.Routines R
                INNER JOIN dbo.Schedules S ON R.RoutineID = S.RoutineID
                INNER JOIN dbo.RoutineActions A ON R.RoutineID = A.RoutineID
                WHERE R.UserID = @UserID
                  AND R.RoutineID = @RoutineID
                  AND S.ScheduleID = @ScheduleID
                  AND A.ActionID = @ActionID
                  AND R.IsEnabled = 1
                  AND S.IsEnabled = 1;";

            using SqlCommand command = new SqlCommand(query, connection, transaction);
            command.Parameters.Add("@UserID", SqlDbType.Int).Value = userID;
            command.Parameters.Add("@RoutineID", SqlDbType.Int).Value = routineID;
            command.Parameters.Add("@ScheduleID", SqlDbType.Int).Value = scheduleID;
            command.Parameters.Add("@ActionID", SqlDbType.Int).Value = actionID;

            using var cancelScope = DatabaseHelper.RegisterCommandCancellation(command, cancellationToken);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        private bool CanExecuteManual(
            SqlConnection connection,
            SqlTransaction transaction,
            int userID,
            int routineID,
            int actionID,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string query = @"
                SELECT COUNT(*)
                FROM dbo.Routines R
                INNER JOIN dbo.RoutineActions A ON R.RoutineID = A.RoutineID
                WHERE R.UserID = @UserID
                  AND R.RoutineID = @RoutineID
                  AND A.ActionID = @ActionID;";

            using SqlCommand command = new SqlCommand(query, connection, transaction);
            command.Parameters.Add("@UserID", SqlDbType.Int).Value = userID;
            command.Parameters.Add("@RoutineID", SqlDbType.Int).Value = routineID;
            command.Parameters.Add("@ActionID", SqlDbType.Int).Value = actionID;

            using var cancelScope = DatabaseHelper.RegisterCommandCancellation(command, cancellationToken);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        private bool AlreadyExecuted(
            SqlConnection connection,
            SqlTransaction transaction,
            int userID,
            int scheduleID,
            int actionID,
            DateTime scheduledAt,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string query = @"
                SELECT COUNT(*)
                FROM dbo.AutomationExecutionLogs WITH (UPDLOCK, HOLDLOCK)
                WHERE UserID = @UserID
                  AND ScheduleID = @ScheduleID
                  AND ActionID = @ActionID
                  AND ScheduledAt = @ScheduledAt;";

            using SqlCommand command = new SqlCommand(query, connection, transaction);
            command.Parameters.Add("@UserID", SqlDbType.Int).Value = userID;
            command.Parameters.Add("@ScheduleID", SqlDbType.Int).Value = scheduleID;
            command.Parameters.Add("@ActionID", SqlDbType.Int).Value = actionID;
            command.Parameters.Add("@ScheduledAt", SqlDbType.DateTime2).Value = scheduledAt;

            using var cancelScope = DatabaseHelper.RegisterCommandCancellation(command, cancellationToken);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        private void SaveExecutionLog(
            SqlConnection connection,
            SqlTransaction transaction,
            int userID,
            int routineID,
            int scheduleID,
            int actionID,
            string actionType,
            DateTime scheduledAt,
            string status,
            int affectedDevices,
            string? errorMessage,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string query = @"
                INSERT INTO dbo.AutomationExecutionLogs
                (
                    UserID, RoutineID, ScheduleID, ActionID, ActionType,
                    ScheduledAt, ExecutedAt, ExecutionStatus, AffectedDevices, ErrorMessage
                )
                VALUES
                (
                    @UserID, @RoutineID, @ScheduleID, @ActionID, @ActionType,
                    @ScheduledAt, SYSDATETIME(), @ExecutionStatus, @AffectedDevices, @ErrorMessage
                );";

            using SqlCommand command = new SqlCommand(query, connection, transaction);
            command.Parameters.Add("@UserID", SqlDbType.Int).Value = userID;
            command.Parameters.Add("@RoutineID", SqlDbType.Int).Value = routineID;
            command.Parameters.Add("@ScheduleID", SqlDbType.Int).Value = scheduleID;
            command.Parameters.Add("@ActionID", SqlDbType.Int).Value = actionID;
            command.Parameters.Add("@ActionType", SqlDbType.NVarChar, 100).Value = actionType;
            command.Parameters.Add("@ScheduledAt", SqlDbType.DateTime2).Value = scheduledAt;
            command.Parameters.Add("@ExecutionStatus", SqlDbType.NVarChar, 20).Value = status;
            command.Parameters.Add("@AffectedDevices", SqlDbType.Int).Value = affectedDevices;

            if (errorMessage != null && errorMessage.Length > 500)
                errorMessage = errorMessage.Substring(0, 500);

            command.Parameters.Add("@ErrorMessage", SqlDbType.NVarChar, 500).Value =
                errorMessage == null ? DBNull.Value : (object)errorMessage;

            using var cancelScope = DatabaseHelper.RegisterCommandCancellation(command, cancellationToken);
            command.ExecuteNonQuery();
        }

        private void SaveFailureLog(
            int userID,
            int routineID,
            int scheduleID,
            int actionID,
            string actionType,
            DateTime scheduledAt,
            string errorMessage)
        {
            try
            {
                using SqlConnection connection = DatabaseConnection.GetConnection();
                connection.Open();

                using SqlTransaction transaction = connection.BeginTransaction(IsolationLevel.Serializable);

                if (!AlreadyExecuted(connection, transaction, userID, scheduleID, actionID, scheduledAt))
                {
                    SaveExecutionLog(
                        connection,
                        transaction,
                        userID,
                        routineID,
                        scheduleID,
                        actionID,
                        actionType,
                        scheduledAt,
                        "Failed",
                        0,
                        errorMessage);
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Unable to save failure log: " + ex.Message);
            }
        }

        // ==========================================
        // HELPERS
        // ==========================================

        private static DateTime NormalizeTimestamp(DateTime dt) =>
            new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second);

        private void SetActiveRoutine(string name)
        {
            lock (stateLock)
            {
                activeRoutineName = name;
            }
        }

        private void RecordActivity(string category, string message)
        {
            var entry = new AutomationActivityEntry(
                DateTime.Now,
                Environment.CurrentManagedThreadId,
                category,
                message);

            lock (stateLock)
            {
                recentActivities.Add(entry);
                if (recentActivities.Count > MaxActivityLogEntries)
                    recentActivities.RemoveAt(0);
            }

            ActivityLogged?.Invoke(this, entry);
        }

        private void RaiseStatusChanged(string statusMessage)
        {
            StatusChanged?.Invoke(this, new AutomationStatusEventArgs(GetSnapshot(), statusMessage));
        }

        // ==========================================
        // DISPOSE ENGINE SAFELY
        // ==========================================

        public void Dispose()
        {
            Task? cleanupToWait;
            lock (lifecycleLock)
            {
                if (isDisposed)
                    return;

                isDisposed = true;
                cleanupToWait = pendingStopCleanupTask;
            }

            StopCore(
                waitForWorkers: true,
                waitTimeout: SynchronizationContext.Current == null
                    ? TimeSpan.FromSeconds(5)
                    : TimeSpan.FromSeconds(2));

            if (cleanupToWait != null && !cleanupToWait.IsCompleted)
            {
                try
                {
                    cleanupToWait.Wait(TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // Ignore prior cleanup errors during disposal.
                }
            }

            try
            {
                wakeSignal.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }
        }
    }
}
