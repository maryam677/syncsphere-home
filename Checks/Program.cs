extern alias server;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using Server = server::SmartHomeServer.Networking.TcpServerService;

bool peerMode = args.Length == 2 && args[1] == "--peer";
if ((!peerMode && args.Length != 1) || !System.Text.RegularExpressions.Regex.IsMatch(args[0], @"\ASyncAudit_[A-Za-z0-9_]+\z"))
    throw new ArgumentException("Supply an isolated SyncAudit_ database created with Install.ps1.");
var cs = $@"Server=(localdb)\MSSQLLocalDB;Database={args[0]};Integrated Security=True;Encrypt=False;";
Environment.SetEnvironmentVariable("SYNCSPHERE_CLIENT_CONNECTION_STRING", cs);
Environment.SetEnvironmentVariable("SYNCSPHERE_SERVER_CONNECTION_STRING", cs);
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

if (peerMode)
{
    await ExtendedChecks.ReceiveInSeparateProcess();
    return;
}

using var db = DatabaseConnection.GetConnection();
db.Open();
Check(db.Database == args[0], "isolated connection");
var email = $"{Guid.NewGuid():N}@example.invalid";
var password = Guid.NewGuid().ToString("N");
var hash = PasswordHelper.HashPassword(password);
Check(PasswordHelper.VerifyPassword(password, hash) && !PasswordHelper.VerifyPassword("", hash), "password verification");
int uid = Registration.Create("Check",email,password) ?? throw new Exception("Registration failed");
Check(Registration.Create("Check",email,password) is null,"duplicate email rollback");
UserSession.Login(uid, "Check", email);
Check(RoomRepository.LoadRooms().Count == 0 && RoomRepository.Save(null,"Study","Office"), "empty account and room create");
int room = RoomRepository.LoadRooms().Single().Id;
Check(RoomRepository.Save(room,"Office","Office"), "room update");
Check(DeviceRepository.Save(new(room,"Desk","Light","WiFi"),null), "create light");
Check(!RoomRepository.Save(null,"Office","Office") && !DeviceRepository.Save(new(room,"Desk","Light","WiFi"),null),
    "duplicate room and device rejected");
int id = DeviceRepository.LoadDevices().Single().DeviceId;
Check(DeviceRepository.Save(new(room,"Desk, West","Light","WiFi"),id), "device update");
Check((await DeviceRepository.LoadSnapshotAsync(int.MaxValue,default)).Devices.Count == 0,"account isolation");
var host = new Server();
var a = new TcpClientService();
var b = new TcpClientService();
const int port = 49315;
async Task Connect(TcpClientService client)
{
    await client.ConnectAsync("127.0.0.1",port);
    await client.AuthenticateAsync(email,password);
}
try
{
    await host.StartAsync(port);
    await Task.WhenAll(Connect(a), Connect(b));
    Check(host.GetConnectedClients().Length == 2 && a.IsAuthenticated && b.IsAuthenticated,"two authenticated TCP clients");
    var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    b.StructuredMessageReceived += m => { if (m.DeviceId == id && m.IsOn == true) received.TrySetResult(true); };
    using var child = await ExtendedChecks.StartPeer(args[0],email,password,uid,id);
    var reply = await a.RequestAsync(new() {Type="DEVICE_CONTROL", RequestId=Guid.NewGuid().ToString("N"), DeviceId=id, IsOn=true});
    Check(reply.Success == true && await received.Task.WaitAsync(TimeSpan.FromSeconds(5)) &&
        DeviceRepository.LoadDevices().Single().IsOn,"SQL power change and peer update");
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
    Check(child.ExitCode == 0,"independent client process received update and read persisted device");
    using (var probe = new System.Net.Sockets.TcpClient())
    {
        await probe.ConnectAsync("127.0.0.1",port);
        using var stream = probe.GetStream();
        using var reader = new StreamReader(stream);
        async Task<bool> Read(string expected) =>
            (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)))?.Contains(expected) == true;
        Check(await Read("WELCOME"),"welcome");
        await stream.WriteAsync("{\"type\":\"PI"u8.ToArray());
        await stream.WriteAsync("NG\"}\ninvalid\n{\"type\":\"PING\"}\n"u8.ToArray());
        Check(await Read("PONG") && await Read("ERROR") && await Read("PONG"),"split and combined frames, invalid JSON recovery");
    }
    await host.StopAsync();
    await a.DisconnectAsync();
    await host.StartAsync(port);
    await Connect(a);
    Check(a.IsAuthenticated,"server restart and reconnect");
}
finally
{
    await Task.WhenAll(a.DisconnectAsync(),b.DisconnectAsync());
    await host.StopAsync();
}
using (var tx = db.BeginTransaction())
{
    var result = AutomationActionExecutor.ExecuteAction(db,tx,uid,"Turn Off Lights",null,null);
    Check(result.AffectedDevices == 1,"automation light action");
    try
    {
        using var fault = new SqlCommand("THROW 51001, 'rollback check', 1;",db,tx);
        fault.ExecuteNonQuery();
    }
    catch (SqlException ex) when (ex.Number == 51001) { tx.Rollback(); }
}
Check(DeviceRepository.LoadDevices().Single().IsOn,"rollback after SQL failure");
RoomRepository.SetPower(room,[id],false);
Check(RoomRepository.LoadRooms().Single().PoweredOn == 0,"room power commit");
RoomRepository.SetPower(room,[id],true);
var lighting = new LightingRepository();
await lighting.ChangeAsync(uid,new(LightingAction.Brightness,id,Brightness:60),default);
await lighting.ChangeAsync(uid,new(LightingAction.Color,id,Color:"#FFAB00"),default);
decimal watts = await EnergyPowerModel.ReadDemandAsync(uid,default);
await EnergySettingsService.SaveEcoModeAsync(uid,true);
Check(watts == 5.4m && await EnergyPowerModel.ReadDemandAsync(uid,default) < watts &&
    EnergyPowerModel.Watts("Camera",100,true).Actual == 8,"brightness and selective Eco Mode");
var now = DateTimeOffset.UtcNow;
Task<int> Sample() => new EnergyConsumptionSimulator(uid).RecordIntervalAsync(now,TimeSpan.FromSeconds(30),default);
Check((await Task.WhenAll(Sample(),Sample())).Sum() == 1 && await Sample() == 0,"concurrent and repeated slot");
var reports = new EnergyReportService();
var report = await reports.GenerateReportAsync(uid,EnergyReportPeriod.Today,null,default);
Check(report.TotalEnergyKWh > 0 && report.EcoSavingsKWh > 0,"energy and savings");
foreach (var period in Enum.GetValues<EnergyReportPeriod>())
{
    var result = await reports.GenerateReportAsync(uid,period,null,default,DateTime.Today,DateTime.Today);
    Check(result.TotalEnergyKWh == report.TotalEnergyKWh, period.ToString());
}
var csv = Path.Combine(AppContext.BaseDirectory,$"{uid}.csv");
await reports.ExportReportToCsvAsync(report,csv);
Check(File.ReadAllText(csv).Contains("\"Desk, West\""),"quoted CSV");
try
{
    await reports.GenerateReportAsync(uid,EnergyReportPeriod.Today,null,new CancellationToken(true));
    throw new Exception("Expected cancellation");
}
catch (OperationCanceledException) { Check(true,"report cancellation"); }
await SecurityTransitions.ApplyAsync(db,uid,"ZONE_ADD",null,null,room,false,"Office","Info",default);
var security = new SqlSecurityRepository();
int zone = (await security.LoadForUserAsync(uid)).Zones.Single().Id;
int unread = NotificationService.GetUnreadCount(uid);
var alert = await SecurityTransitions.ApplyAsync(db,uid,"MANUAL_ALERT",zone,null,null,false,"Check","Warning",default);
Check(alert.Notified && NotificationService.GetUnreadCount(uid) == unread+1 &&
    (await security.LoadForUserAsync(uid)).History.Count > 0,"security event and unread notification");
await ExtendedChecks.CancelReport(reports, uid);
await CheckWindows(email, password, uid);
UserSession.Login(uid,"Check",email);
string replacement = Guid.NewGuid().ToString("N");
Check(!await WinFormsApp2.Popups.ChangePasswordForm.TryChangeAsync(uid,"wrong",replacement),
    "reject wrong current password");
Check(await WinFormsApp2.Popups.ChangePasswordForm.TryChangeAsync(uid,password,replacement) &&
    !await WinFormsApp2.Popups.ChangePasswordForm.TryChangeAsync(uid,password,Guid.NewGuid().ToString("N")),
    "password replacement and stale password rejection");
await ExtendedChecks.Schedules(db, uid, id);
await ExtendedChecks.History(db,uid,id,reports);
UserSession.Logout();
SqlConnection.ClearAllPools();
UserSession.Login(uid,"Check",email);
Check(DeviceRepository.LoadDevices().Single().Name == "Desk, West","session reload");
await ExtendedChecks.Sensors(db,uid,room,zone);
Check(DeviceRepository.Delete(id,DeviceRepository.PreviewDelete(id)!) == DeviceDeleteResult.Deleted,"device cleanup");
Check(RoomRepository.Delete(RoomRepository.PreviewDelete(room)!) == RoomDeleteResult.Deleted,"room cleanup");
UserSession.Logout();

static Task CheckWindows(string email, string password, int uid)
{
    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var thread = new Thread(() =>
    {
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            ThemeManager.Initialize();
            using var bar = new WinFormsApp2.Controls.SimpleProgressBar { Value = 80, Maximum = 40 };
            Check(bar.Value == 40,"progress clamp");
            bar.Value = 1;
            using var pixels = new Bitmap(bar.Width,bar.Height);
            bar.DrawToBitmap(pixels,bar.ClientRectangle);
            Check(pixels.GetPixel(2,3).ToArgb() == bar.BarColor.ToArgb(),"small progress fill");

            using var console = new server::SmartHomeServer.SmartHomeServer();
            using var shell = new WinFormsApp2.main();
            shell.WindowState = FormWindowState.Normal;
            shell.Size = new Size(1366,768);
            shell.ShowInTaskbar = false;
            shell.Opacity = 0;
            shell.Shown += async (_, _) =>
            {
                try
                {
                    Console.WriteLine($"DISPLAY {shell.DeviceDpi} DPI");
                    console.ShowInTaskbar = false;
                    console.Opacity = 0;
                    console.Show();
                    console.Controls.Find("txtPort",true).Single().Text = "49315";
                    var startServer = (Button)console.Controls.Find("btnStartServer",true).Single();
                    var stopServer = (Button)console.Controls.Find("btnStopServer",true).Single();
                    Check(new[] { startServer, stopServer, (Button)console.Controls.Find("btnBroadcast",true).Single() }
                        .All(b => b.Region is { } mask && !mask.IsVisible(0,0) && mask.IsVisible(b.Width/2,b.Height/2)),
                        "server button regions preserve centers and clip corners");
                    startServer.PerformClick();
                    await Task.Delay(150);
                    Check(stopServer.Enabled && !startServer.Enabled, "server GUI start");
                    stopServer.PerformClick();
                    for (int i=0;i<60 && !startServer.Enabled;i++) await Task.Delay(50);
                    Check(startServer.Enabled && !stopServer.Enabled, "server GUI stop");
                    ExtendedChecks.Render(console,"server");
                    console.Hide();
                    ExtendedChecks.Dialogs();
                    var area = shell.Controls.Find("pnlMainArea",true).Single();
                    foreach (string name in new[]{"btnRooms","btnDevices","btnlight","btnenergy","btnautomation","btnsecurity","btnHome","btnDevices"})
                    {
                        var old = area.Controls[0];
                        ((Button)shell.Controls.Find(name,true).Single()).PerformClick();
                        await Task.Delay(450);
                        ExtendedChecks.Render(shell, name);
                        ExtendedChecks.CheckLayout(shell, name);
                        Check(area.Controls.Count > 0 && old != area.Controls[0],name);
                        Check(old.IsDisposed, name + " releases previous page");
                        shell.Size = new Size(1150,760);
                        if (name == "btnenergy")
                        {
                            Button Action(string key) => (Button)area.Controls.Find(key,true).Single();
                            Action("btnJumpEnergyReport").PerformClick();
                            Action("btnGenerateEnergyReport").PerformClick();
                            for (int i=0;i<100 && !Action("btnExportEnergyReport").Enabled;i++) await Task.Delay(100);
                            Check(Action("btnExportEnergyReport").Enabled,"Energy page generated report ready to export");
                            ExtendedChecks.Render(shell,"report");
                        }
                        if (name == "btnautomation")
                        {
                            ((Button)area.Controls.Find("btnJumpWorkerMonitor",true).Single()).PerformClick();
                            await Task.Delay(150);
                            ExtendedChecks.Render(shell,"worker");
                        }
                        if (name == "btnHome")
                        {
                            Button refresh = (Button)area.Controls.Find("btnDashboardRefreshNow",true).Single();
                            Button cancel = (Button)area.Controls.Find("btnDashboardCancelSync",true).Single();
                            for (int i=0;i<100 && !refresh.Enabled;i++) await Task.Delay(50);
                            refresh.PerformClick();
                            bool started = cancel.Enabled;
                            cancel.PerformClick();
                            for (int i=0;i<100 && !refresh.Enabled;i++) await Task.Delay(50);
                            Check(started && refresh.Enabled && !cancel.Enabled,"Home refresh and cancel recovery");
                        }
                        if (name != "btnsecurity") continue;
                        var grid = Descendants(area).OfType<DataGridView>().Single(g => g.DataSource is System.Data.DataView);
                        for (int i=0; grid.Rows.Count==0 && i<50; i++) await Task.Delay(100);
                        Check(grid.Rows.Count == 1,"bound security history");
                        grid.Sort(grid.Columns[0],System.ComponentModel.ListSortDirection.Descending);
                        var search = Descendants(area).OfType<TextBox>().Single(t => t.AccessibleName=="Filter security history");
                        search.Text = "['*%]";
                        Check(grid.Rows.Count == 0,"literal filter");
                        search.Clear();
                        Check(grid.Rows.Count == 1,"reset filter");
                        Color dark = grid.BackgroundColor;
                        await ThemeManager.SaveAsync(UserSession.UserID,ThemeManager.Light);
                        Check(ThemeManager.IsLight && grid.BackgroundColor != dark,"light grid");
                        await ThemeManager.SaveAsync(UserSession.UserID,ThemeManager.Dark);
                        Check(!ThemeManager.IsLight && grid.BackgroundColor == dark,"restore dark grid");
                        using var image = new Bitmap(area.Width,area.Height);
                        area.DrawToBitmap(image,area.ClientRectangle);
                    }
                    foreach (var name in new[]{"btnMyProfile","btnAccountSettings","btnViewAllNotifications"})
                    {
                        var old = area.Controls[0];
                        var button = (Button)shell.Controls.Find(name,true).Single();
                        if (name == "btnViewAllNotifications")
                        {
                            ((Button)shell.Controls.Find("btnNotifications",true).Single()).PerformClick();
                            for (int i=0;i<50 && !Descendants(button.Parent!).OfType<WinFormsApp2.Controls.RoundedCard>().Any();i++)
                                await Task.Delay(50);
                            Check(button.Visible && Descendants(button.Parent!).OfType<WinFormsApp2.Controls.RoundedCard>().Any(),
                                "bell opens populated popup");
                            ExtendedChecks.Render(shell,"bell");
                        }
                        else button.Parent!.Show();
                        button.PerformClick();
                        await Task.Delay(400);
                        Check(old != area.Controls[0],name);
                        ExtendedChecks.Render(shell, name);
                        ExtendedChecks.CheckLayout(shell, name);
                    }
                    foreach (var name in new[]{"btnUnread","btnAll","btnMarkAllRead"})
                    {
                        ((Button)area.Controls.Find(name,true).Single()).PerformClick();
                        await Task.Delay(250);
                    }
                    Check(NotificationService.GetUnreadCount(UserSession.UserID)==0,"mark all read");
                    await ThemeManager.SaveAsync(UserSession.UserID, ThemeManager.Light);
                    foreach (string key in new[] {"btnRooms","btnDevices","btnenergy","btnlight","btnautomation","btnHome"})
                    {
                        ((Button)shell.Controls.Find(key,true).Single()).PerformClick();
                        await Task.Delay(220);
                        ExtendedChecks.Render(shell,key+"Light");
                        Check(ThemeManager.IsLight && area.Controls[0].BackColor.GetBrightness() > .6f,key+" light surface");
                    }
                    await ThemeManager.SaveAsync(UserSession.UserID, ThemeManager.Dark);
                    var menu = shell.Controls.Find("pnlProfileMenu",true).Single();
                    menu.Show();
                    shell.BeginInvoke(() =>
                    {
                        var prompt = Application.OpenForms.OfType<WinFormsApp2.Popups.LogoutConfirmForm>().Single();
                        ((Button)prompt.Controls.Find("btnsave",true).Single()).PerformClick();
                    });
                    ((Button)shell.Controls.Find("btnLogout",true).Single()).PerformClick();
                }
                catch (Exception ex)
                {
                    done.TrySetException(ex);
                    if (!shell.IsDisposed) shell.Close();
                }
            };
            Application.Run(shell);
            Check(shell.IsDisposed, "confirmed logout disposes shell");
            UserSession.Logout();
            using var login = new WinFormsApp2.Forms.LoginForm(
                Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N") + ".txt"), 49315)
                { Opacity = 0, ShowInTaskbar = false };
            login.Shown += async (_, _) =>
            {
                try
                {
                    console.Show();
                    ((Button)console.Controls.Find("btnStartServer",true).Single()).PerformClick();
                    await Task.Delay(250);
                    static bool Fits(Form form) => form.AcceptButton is Button action &&
                        action.Region is { } region && !region.IsVisible(0,0) &&
                        action.Width >= TextRenderer.MeasureText(action.Text, action.Font).Width + 12 &&
                        action.Parent!.ClientRectangle.Contains(action.Bounds);
                    Check(Fits(login), "sign-in default button fits");
                    bool registrationFits = false;
                    ExtendedChecks.Render(login,"login");
                    login.BeginInvoke(() =>
                    {
                        var register = Application.OpenForms.OfType<WinFormsApp2.Forms.RegesterForm>().Single();
                        register.Opacity = 0;
                        registrationFits = Fits(register);
                        ExtendedChecks.Render(register,"register");
                        ((Button)register.Controls.Find("btnGoLogin",true).Single()).PerformClick();
                    });
                    ((Button)login.Controls.Find("btnGoRegister",true).Single()).PerformClick();
                    Check(registrationFits, "create account default button fits");
                    Check(login.Visible && !Application.OpenForms.OfType<WinFormsApp2.Forms.RegesterForm>().Any(),
                        "registration returns to sign in");
                    login.Controls.Find("txtEmail",true).Single().Text = email;
                    var secret = login.Controls.Find("txtPassword",true).Single();
                    secret.Text = password;
                    var submit = (Button)login.Controls.Find("btnLogin",true).Single();
                    submit.PerformClick();
                    Check(secret.Text.Length == 0 && !submit.Enabled,"sign-in clears secret and blocks repeat clicks");
                    for (int i=0;i<100 && login.Visible;i++) await Task.Delay(100);
                    var dashboard = Application.OpenForms.OfType<WinFormsApp2.main>().Single();
                    Check(UserSession.UserID == uid && NetworkManager.Instance.IsAuthenticated,
                        "login form opens authenticated TCP dashboard");
                    using (var network = new WinFormsApp2.Forms.NetworkConnectionForm { Opacity = 0, ShowInTaskbar = false })
                    {
                        network.Show(dashboard);
                        var log = network.Controls.Find("rtbActivityLog", true).Single();
                        ((Button)network.Controls.Find("btnPing",true).Single()).PerformClick();
                        for (int i=0;i<50 && !log.Text.Contains("PONG");i++) await Task.Delay(100);
                        Check(log.Text.Contains("PONG"), "network dialog receives ping reply");
                        ExtendedChecks.Render(network, "connected");
                        network.Close();
                    }
                    dashboard.Close();
                    for (int i=0;i<100 && !submit.Enabled;i++) await Task.Delay(100);
                    Check(login.Visible && submit.Enabled && !UserSession.IsLoggedIn &&
                        !NetworkManager.Instance.IsAuthenticated, "dashboard exit clears SQL and TCP session");
                    ((Button)console.Controls.Find("btnStopServer",true).Single()).PerformClick();
                    await Task.Delay(250);
                }
                catch (Exception ex) { done.TrySetException(ex); }
                finally { login.Close(); }
            };
            Application.Run(login);
            done.TrySetResult();
        }
        catch (Exception ex) { done.TrySetException(ex); }
    }) { IsBackground=true };
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    return done.Task.WaitAsync(TimeSpan.FromSeconds(95));

    static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));
}
