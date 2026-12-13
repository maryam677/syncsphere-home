using System.Diagnostics;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.Popups;
using WinFormsApp2.Forms;

internal static class ExtendedChecks
{
    static void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    internal static async Task<Process> StartPeer(string database, string email, string password, int uid, int device)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"SyncSphere.Checks.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        start.ArgumentList.Add(database);
        start.ArgumentList.Add("--peer");
        var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start peer.");
        try
        {
            using (var input = process.StandardInput)
            {
                await input.WriteLineAsync(email);
                await input.WriteLineAsync(password);
                await input.WriteLineAsync(uid.ToString());
                await input.WriteLineAsync(device.ToString());
            }
            Require(await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)) == "READY",
                "secondary process authenticated");
            return process;
        }
        catch { process.Dispose(); throw; }
    }

    internal static async Task ReceiveInSeparateProcess()
    {
        string email = Console.ReadLine()!;
        string password = Console.ReadLine()!;
        int uid = int.Parse(Console.ReadLine()!);
        int device = int.Parse(Console.ReadLine()!);
        var client = TcpClientService.Instance;
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StructuredMessageReceived += message =>
        {
            if (message.DeviceId == device && message.IsOn == true) received.TrySetResult();
        };
        try
        {
            await client.ConnectAsync("127.0.0.1",49315);
            await client.AuthenticateAsync(email,password);
            Console.WriteLine("READY");
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var data = await DeviceRepository.LoadSnapshotAsync(uid,default);
            if (!data.Devices.Any(d => d.DeviceId == device && d.IsOn)) throw new Exception("Missing peer state");
        }
        finally { await client.DisconnectAsync(); }
    }

    internal static async Task Sensors(SqlConnection db, int uid, int room, int zone)
    {
        foreach (string type in new[]{"Motion Sensor","Door Sensor","Smart Door Lock","Security Camera"})
            if (!DeviceRepository.Save(new(room,type,type,"WiFi"),null))
                throw new Exception("Cannot create simulated sensor");
        var devices = DeviceRepository.LoadDevices().Where(d=>d.Type!="Light").ToList();
        RoomRepository.SetPower(room,devices.Select(d=>d.DeviceId),true);
        Task<SecurityChange> Act(string name) =>
            SecurityTransitions.ApplyAsync(db,uid,name,zone,null,null,false,null,"Info",default);
        Require((await Act("ARM")).Changed, "arm with powered sensors");
        Require((await Act("MOTION_DETECTED")).Notified, "motion alert notification");
        Require(!(await Act("MOTION_DETECTED")).Changed, "suppress duplicate motion");
        Require((await Act("ACK_ALARM")).Changed && (await Act("CLEAR_ALARM")).Changed, "acknowledge and clear");
        Require((await Act("DISARM")).Changed, "disarm");
        Require((await Act("DOOR_OPENED")).Changed && (await Act("DOOR_CLOSED")).Changed, "door observations");
        Require((await Act("LOCK")).Changed && !(await Act("LOCK")).Changed && (await Act("UNLOCK")).Changed,
            "lock transitions and duplicate suppression");
        Require((await Act("CAMERA_OFF")).Changed && !DeviceRepository.LoadDevices().Single(d=>d.Type=="Security Camera").IsOn &&
            (await Act("CAMERA_ON")).Changed, "camera power persisted");
        Require((await Act("RESET_ZONE")).Changed,"reset observations");
        foreach (var device in devices)
            if (DeviceRepository.Delete(device.DeviceId,DeviceRepository.PreviewDelete(device.DeviceId)!) != DeviceDeleteResult.Deleted)
                throw new Exception("Security device cleanup");
        Require((await new SqlSecurityRepository().LoadForUserAsync(uid)).Devices.Count==0,"deleted sensors removed");
    }

    internal static async Task History(SqlConnection db, int uid, int device, EnergyReportService reports)
    {
        var today = DateTime.Today;
        using var insert = new SqlCommand("""
            INSERT dbo.EnergyReadings(DeviceID,ReadingTime,EnergyKWh)
            VALUES (@id,DATEADD(day,-6,@today),1),(@id,DATEADD(day,-7,@today),2),
                (@id,DATEADD(day,-29,@today),4),(@id,DATEADD(day,-30,@today),8),
                (@id,DATEADD(month,-7,@today),16);
            """,db);
        insert.Parameters.AddWithValue("@id",device);
        insert.Parameters.AddWithValue("@today",today);
        insert.ExecuteNonQuery();
        async Task<decimal> Total(EnergyReportPeriod period) =>
            (await reports.GenerateReportAsync(uid,period,null,default)).TotalEnergyKWh;
        decimal baseline = await Total(EnergyReportPeriod.Today);
        Require(await Total(EnergyReportPeriod.Last7Days)==baseline+1,"7-day inclusive boundary");
        Require(await Total(EnergyReportPeriod.Last30Days)==baseline+7,"30-day inclusive boundary");
        Require(await Total(EnergyReportPeriod.Last6Months)==baseline+15,"exclude older history");
        Require(await Total(EnergyReportPeriod.AllTime)==baseline+31,"all-time history");
        var range = await reports.GenerateReportAsync(uid,EnergyReportPeriod.Custom,null,default,today.AddDays(-7),today.AddDays(-6));
        Require(range.TotalEnergyKWh==3,"custom date endpoints");
    }

    internal static async Task Schedules(SqlConnection db, int uid, int device)
    {
        using var setup = new SqlCommand("""
            INSERT dbo.Routines(UserID,RoutineName,TriggerType,IsEnabled,CreatedAt)
            VALUES (@user,'Weekly QA','Time',1,SYSDATETIME());
            DECLARE @routine int=SCOPE_IDENTITY();
            INSERT dbo.RoutineActions(RoutineID,DeviceID,ActionType,ActionOrder)
            VALUES (@routine,@device,'Turn Off Device',1);
            INSERT dbo.Schedules(RoutineID,StartTime,IsEnabled,CreatedAt)
            VALUES (@routine,'10:00',1,SYSDATETIME());
            DECLARE @schedule int=SCOPE_IDENTITY();
            INSERT dbo.ScheduleDays(ScheduleID,DayOfWeek) VALUES (@schedule,1);
            SELECT @schedule;
            """,db);
        setup.Parameters.AddWithValue("@user",uid);
        setup.Parameters.AddWithValue("@device",device);
        int schedule = (int)setup.ExecuteScalar()!;
        using var logs = new SqlCommand("SELECT COUNT(*) FROM dbo.AutomationExecutionLogs WHERE ScheduleID=@id AND ExecutionStatus='Success'",db);
        logs.Parameters.AddWithValue("@id",schedule);
        int Count() => (int)logs.ExecuteScalar()!;
        DateTime monday = new(2026,12,7,10,0,0);
        bool Tick(AutomationEngine engine, DateTime time) =>
            engine.CheckScheduledRoutines(uid,time.AddSeconds(-5),time,default);
        using var worker = new AutomationEngine();
        using var peer = new AutomationEngine();
        Require(!Tick(worker,monday.AddDays(1)) && !Tick(worker,monday.AddSeconds(-1)), "weekly day and time bounds");
        var race = await Task.WhenAll(Task.Run(()=>Tick(worker,monday)),Task.Run(()=>Tick(peer,monday)));
        Require(race.Count(x=>x)==1 && Count()==1 && !DeviceRepository.LoadDevices().Single().IsOn,"concurrent scheduler execution");
        using var restarted = new AutomationEngine();
        Require(!Tick(restarted,monday) && Count()==1,"persisted duplicate guard after engine recreation");
        RoomRepository.SetPower(RoomRepository.LoadRooms().Single().Id,[device],true);
        Require(Tick(restarted,monday.AddDays(7)) && Count()==2,"weekly recurrence");
        using var change = new SqlCommand("UPDATE dbo.Schedules SET IsEnabled=0 WHERE ScheduleID=@id",db);
        change.Parameters.AddWithValue("@id",schedule);
        change.ExecuteNonQuery();
        Require(!Tick(worker,monday.AddDays(14)) && Count()==2,"disabled schedule");
        using var cancel = new CancellationTokenSource();
        try
        {
            await worker.RunAllEnabledRoutinesAsync(uid,new CancelBatch(cancel),cancel.Token);
            throw new Exception("Batch ignored cancellation");
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested)
        {
            Require(!worker.HasActiveWorkers,"batch cancellation cleans workers");
        }
        RoomRepository.SetPower(RoomRepository.LoadRooms().Single().Id,[device],true);
        change.CommandText = """
            UPDATE dbo.Schedules SET IsEnabled=1, StartTime=CONVERT(time(0),DATEADD(second,3,SYSDATETIME())) WHERE ScheduleID=@id;
            INSERT dbo.ScheduleDays(ScheduleID,DayOfWeek) VALUES (@id,0),(@id,2),(@id,3),(@id,4),(@id,5),(@id,6);
            """;
        change.ExecuteNonQuery();
        worker.Start();
        try
        {
            for(int i=0;i<60 && Count()<3;i++) await Task.Delay(250);
            Require(Count()==3 && !DeviceRepository.LoadDevices().Single().IsOn,"live scheduler tick");
        }
        finally { await worker.StopAsync(); }
        Require(!worker.HasActiveWorkers,"scheduler shutdown");
    }

    sealed class CancelBatch(CancellationTokenSource source) : IProgress<AutomationBatchProgress>
    {
        public void Report(AutomationBatchProgress item) => source.Cancel();
    }

    internal static void Render(Form form, string name)
    {
        using var bitmap = new Bitmap(form.Width,form.Height);
        form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
        if(Environment.GetEnvironmentVariable("SYNCSPHERE_CHECK_IMAGES")=="1")
        {
            using var thumbnail = new Bitmap(bitmap,Math.Min(720,form.Width),form.Height*Math.Min(720,form.Width)/form.Width);
            thumbnail.Save(Path.Combine(AppContext.BaseDirectory,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    sealed class CancelReportProgress(CancellationTokenSource source) : IProgress<EnergyReportProgress>
    {
        public void Report(EnergyReportProgress item)
        {
            if (item.Percentage >= 10 && item.Percentage < 100) source.Cancel();
        }
    }

    internal static async Task CancelReport(EnergyReportService reports, int uid)
    {
        using var source = new CancellationTokenSource();
        try
        {
            await reports.GenerateReportAsync(uid,EnergyReportPeriod.Today,new CancelReportProgress(source),source.Token);
            throw new Exception("Expected in-flight cancellation");
        }
        catch(OperationCanceledException) when(source.IsCancellationRequested)
        {
            Require(true,"cancel report after progress");
        }
    }

    internal static void CheckLayout(Form shell, string name)
    {
        (string,string)[] pairs = name switch
        {
            "btnHome" => [("pnlAsyncMonitor","Roundpanel"),("pnlAsyncMonitor","piclivingroom"),("pnlAsyncMonitor","lblDeviceOverview")],
            "btnenergy" => [("btnJumpEnergyReport","lbltime"),("btnJumpEnergyReport","lblsticker"),("btnGenerateEnergyReport","btnCancelEnergyReport"),("btnExportEnergyReport","btnCancelEnergyReport")],
            "btnautomation" => [("btnJumpWorkerMonitor","btnCreateRoutine"),("btnCreateRoutine","btnCreateRule"),("btnRunAllRoutines","btnCancelBatch")],
            "btnViewAllNotifications" => [("btnClearAll","flpNotifications")],
            "btnMyProfile" => [("lblProfileTitle","lblProfileSubtitle"),("lblDevicesCount","lblDevicesText")],
            _ => []
        };
        if (pairs.Length == 0) return;
        var original = shell.Size;
        Control Find(string key) => shell.Controls.Find(key,true).Single();
        foreach (Size size in new Size[] { new(1024,720),new(1280,720),new(1366,768) })
        {
            shell.Size = size;
            if (shell.Size != size) Console.WriteLine($"Display constrained {size} to {shell.Size}");
            if (name is "btnautomation" or "btnenergy")
            {
                var card = Find(name == "btnautomation" ? "pnlWorkerMonitor" : "pnlEnergyReport");
                Require(card.Width <= card.Parent!.ClientSize.Width &&
                    card.Controls.OfType<Button>().All(b => card.ClientRectangle.Contains(b.Bounds)),
                    $"{name} action buttons fit {shell.Width} ({card.Width} of {card.Parent!.ClientSize.Width})");
            }
            foreach (var (a,b) in pairs)
            {
                var first = Find(a);
                var second = Find(b);
                Require(first.Parent == second.Parent && !first.Bounds.IntersectsWith(second.Bounds),
                    $"{name} {shell.Width}x{shell.Height} {a} clear of {b}");
            }
        }
        shell.Size = original;
    }

    internal static void Dialogs()
    {
        var room = RoomRepository.LoadRooms().Single();
        var device = DeviceRepository.LoadDevices().Single();
        Func<Form>[] dialogs = [
            ()=>new AddRoomForm(), ()=>new AddDeviceForm([device.Room]),
            ()=>new AddRoomForm(room), ()=>new AddDeviceForm([device.Room],device),
            ()=>new DeviceDetailsForm(device,[device.Room]),
            ()=>new Smarthome_net9.DevicePopup(device.Name,room.Name,device.IsOn),
            ()=>new RoomDetailsForm(room,[device]), ()=>new RoomDetailsForm(RoomRepository.PreviewDelete(room.Id)!),
             ()=>new CreateRoutineForm(),
            ()=>new CreateRuleForm(), ()=>new ScheduleForm(), ()=>new TriggerDetailsForm(),
            ()=>new EditProfileForm(), ()=>new ChangePasswordForm(), ()=>new RoomSettingsForm(),
            ()=>new LogoutConfirmForm(), ()=>new NetworkConnectionForm()
        ];
        foreach(var factory in dialogs)
        {
            using var dialog = factory();
            dialog.ShowInTaskbar=false;
            dialog.Opacity=0;
            dialog.Shown += (_,_) =>
            {
                Render(dialog,dialog.GetType().Name);
                if (dialog.CancelButton is Button cancel) cancel.PerformClick();
                else dialog.Close();
            };
            var result = dialog.ShowDialog();
            if (dialog.CancelButton != null)
                Require(result == DialogResult.Cancel,dialog.GetType().Name+" cancel");
            Require(!dialog.Visible,dialog.GetType().Name+" render and close");
        }
    }
}
