extern alias server;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using Server = server::SmartHomeServer.Networking.TcpServerService;

if (args.Length != 1 || !System.Text.RegularExpressions.Regex.IsMatch(args[0], @"\ASyncAudit_[A-Za-z0-9_]+\z"))
    throw new ArgumentException("Supply an isolated SyncAudit_ database created with Install.ps1.");
var cs = $@"Server=(localdb)\MSSQLLocalDB;Database={args[0]};Integrated Security=True;Encrypt=False;";
Environment.SetEnvironmentVariable("SYNCSPHERE_CLIENT_CONNECTION_STRING", cs);
Environment.SetEnvironmentVariable("SYNCSPHERE_SERVER_CONNECTION_STRING", cs);
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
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
    var reply = await a.RequestAsync(new() {Type="DEVICE_CONTROL", RequestId=Guid.NewGuid().ToString("N"), DeviceId=id, IsOn=true});
    Check(reply.Success == true && await received.Task.WaitAsync(TimeSpan.FromSeconds(5)) &&
        DeviceRepository.LoadDevices().Single().IsOn,"SQL power change and peer update");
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
await CheckWindows();
UserSession.Logout();
SqlConnection.ClearAllPools();
UserSession.Login(uid,"Check",email);
Check(DeviceRepository.LoadDevices().Single().Name == "Desk, West","session reload");
Check(DeviceRepository.Delete(id,DeviceRepository.PreviewDelete(id)!) == DeviceDeleteResult.Deleted,"device cleanup");
Check(RoomRepository.Delete(RoomRepository.PreviewDelete(room)!) == RoomDeleteResult.Deleted,"room cleanup");
UserSession.Logout();

static Task CheckWindows()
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
            using var login = new WinFormsApp2.Forms.LoginForm();
            using var registration = new WinFormsApp2.Forms.RegesterForm();
            using var console = new server::SmartHomeServer.SmartHomeServer();
            using var shell = new WinFormsApp2.main();
            shell.ShowInTaskbar = false;
            shell.Opacity = 0;
            shell.Shown += async (_, _) =>
            {
                try
                {
                    var area = shell.Controls.Find("pnlMainArea",true).Single();
                    foreach (string name in new[]{"btnRooms","btnDevices","btnlight","btnenergy","btnautomation","btnsecurity","btnHome","btnDevices"})
                    {
                        var old = area.Controls[0];
                        ((Button)shell.Controls.Find(name,true).Single()).PerformClick();
                        await Task.Delay(450);
                        Check(area.Controls.Count > 0 && old != area.Controls[0],name);
                        shell.Size = new Size(1150,760);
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
                        button.Parent!.Show();
                        button.PerformClick();
                        await Task.Delay(400);
                        Check(old != area.Controls[0],name);
                    }
                    foreach (var name in new[]{"btnUnread","btnAll","btnMarkAllRead"})
                    {
                        ((Button)area.Controls.Find(name,true).Single()).PerformClick();
                        await Task.Delay(250);
                    }
                    Check(NotificationService.GetUnreadCount(UserSession.UserID)==0,"mark all read");
                }
                catch (Exception ex) { done.TrySetException(ex); }
                finally { shell.Close(); }
            };
            Application.Run(shell);
            done.TrySetResult();
        }
        catch (Exception ex) { done.TrySetException(ex); }
    }) { IsBackground=true };
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    return done.Task.WaitAsync(TimeSpan.FromSeconds(45));

    static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));
}
