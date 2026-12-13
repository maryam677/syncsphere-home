using global::SmartHomeServer.Networking;

namespace SmartHomeServer
{
    public partial class SmartHomeServer : Form
    {
        private readonly TcpServerService server = new();

        private bool shuttingDown = false;
        private bool busy = false;
        private bool broadcasting = false;
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> pendingLog = new();
        private int logDispatchQueued;

        public SmartHomeServer()
        {
            InitializeComponent();
            DoubleBuffered = true;
            ApplyConsolePalette();
            foreach (Button action in new[] { btnStartServer, btnStopServer, btnBroadcast })
            {
                void UpdateCorners()
                {
                    using var path = WinFormsApp2.Controls.RoundedCard.CreatePath(
                        action.ClientRectangle, 8f * action.DeviceDpi / 96);
                    action.Region = new Region(path);
                }
                action.SizeChanged += (_, _) => UpdateCorners();
                action.DpiChangedAfterParent += (_, _) => UpdateCorners();
                UpdateCorners();
            }
            lblTitle.Text = "SyncSphere Server";
            lblSubtitle.Text = "Local TCP connections and activity";
            lblTitle.Top = 2;
            lblSubtitle.Top = lblTitle.Bottom;
            pnlHeader.Height = lblSubtitle.Bottom + 6;
            pnlClients.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom;
            void ArrangeConsole()
            {
                int gap = Math.Max(10, DeviceDpi / 7);
                int width = ClientSize.Width - gap * 2;
                pnlConnection.SetBounds(gap, pnlHeader.Bottom + gap, width, lblServerStatus.Bottom + gap);
                pnlBroadcast.SetBounds(gap, ClientSize.Height - pnlBroadcast.Height - gap, width, pnlBroadcast.Height);
                int top = pnlConnection.Bottom + gap;
                int height = Math.Max(140, pnlBroadcast.Top - gap - top);
                pnlClients.SetBounds(gap, top, width / 3, height);
                pnlActivityLog.SetBounds(pnlClients.Right + gap, top, width - pnlClients.Width - gap, height);
                lstClients.Top = lblClientCount.Bottom + 4;
                lstClients.Height = Math.Max(20, height - lstClients.Top - gap);
            }
            ClientSizeChanged += (_, _) => ArrangeConsole();
            Load += (_, _) => ArrangeConsole();

            // Server Events
            server.LogReceived += AppendLog;
            server.ClientsChanged += UpdateClients;

            // Button Events
            btnStartServer.Click += BtnStartServer_Click;
            btnStopServer.Click += BtnStopServer_Click;
            btnBroadcast.Click += BtnBroadcast_Click;

            // Form Closing Event
            FormClosing += ServerForm_FormClosing;

            UpdateServerUI();

            rtbServerLog.Text = "Server is ready." + Environment.NewLine;
        }

        private void ApplyConsolePalette()
        {
            if (SystemInformation.HighContrast)
                return;

            BackColor = Color.FromArgb(16, 12, 31);
            Color card = Color.FromArgb(27, 22, 48);
            foreach (Panel panel in new[] { pnlHeader, pnlConnection, pnlClients, pnlActivityLog, pnlBroadcast })
                panel.BackColor = card;
            lblPort.BackColor = card;
            lstClients.BackColor = rtbServerLog.BackColor = BackColor;
            txtPort.BackColor = txtBroadcastMessage.BackColor = Color.FromArgb(44, 35, 72);
            btnStartServer.FlatAppearance.MouseOverBackColor = Color.FromArgb(136, 90, 246);
            btnBroadcast.FlatAppearance.MouseOverBackColor = btnStartServer.FlatAppearance.MouseOverBackColor;
            btnStopServer.FlatAppearance.MouseOverBackColor = Color.FromArgb(181, 65, 91);
        }

        // =========================
        // Start Server
        // =========================

        private async void BtnStartServer_Click(
            object? sender, EventArgs e)
        {
            if (busy || shuttingDown || server.IsRunning)
                return;

            if (!int.TryParse(txtPort.Text, out int port)
                || port < 1 || port > 65535)
            {
                MessageBox.Show(
                    "Please enter a valid port number (1-65535).",
                    "Invalid Port",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);

                return;
            }

            busy = true;
            UpdateServerUI();

            try
            {
                await server.StartAsync(port);
            }
            catch (Exception ex)
            {
                AppendLog("Start error: " + ex.Message);

                MessageBox.Show(
                    ex.Message,
                    "Server Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                busy = false;
                UpdateServerUI();
            }
        }

        // =========================
        // Stop Server
        // =========================

        private async void BtnStopServer_Click(
            object? sender, EventArgs e)
        {
            if (busy || broadcasting || shuttingDown)
                return;

            busy = true;
            UpdateServerUI();

            try
            {
                await server.StopAsync();
            }
            catch (Exception ex)
            {
                AppendLog("Stop error: " + ex.Message);
            }
            finally
            {
                busy = false;
                UpdateServerUI();
            }
        }

        // =========================
        // Broadcast Message
        // =========================

        private async void BtnBroadcast_Click(
            object? sender, EventArgs e)
        {
            if (busy || broadcasting || shuttingDown)
                return;

            string message = txtBroadcastMessage.Text.Trim();

            if (string.IsNullOrWhiteSpace(message))
            {
                MessageBox.Show("Please enter a message.");
                return;
            }

            if (!server.IsRunning ||
                server.GetConnectedClients().Length == 0)
            {
                MessageBox.Show("No connected clients.");
                return;
            }

            broadcasting = true;
            UpdateServerUI();

            try
            {
                await server.BroadcastAsync(message);

                txtBroadcastMessage.Clear();
            }
            catch (Exception ex)
            {
                AppendLog("Broadcast error: " + ex.Message);
            }
            finally
            {
                broadcasting = false;
                UpdateServerUI();
            }
        }

        // =========================
        // Thread-Safe GUI Updates
        // =========================

        private void RunOnUI(Action action)
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsDisposed && !Disposing)
                            action();
                    }));
                }
                catch (InvalidOperationException)
                {
                    // Form is closing or handle is unavailable.
                }

                return;
            }

            action();
        }

        // =========================
        // Server Activity Log
        // =========================

        private void AppendLog(string message)
        {
            if (IsDisposed || Disposing)
                return;

            pendingLog.Enqueue(message);
            ScheduleLogDispatch();
        }

        private void ScheduleLogDispatch()
        {
            if (IsDisposed || Disposing || !IsHandleCreated ||
                Interlocked.Exchange(ref logDispatchQueued, 1) != 0)
                return;

            try
            {
                BeginInvoke(FlushPendingLog);
            }
            catch (InvalidOperationException)
            {
                Interlocked.Exchange(ref logDispatchQueued, 0);
            }
        }

        private void FlushPendingLog()
        {
            if (IsDisposed || Disposing)
                return;

            var batch = new System.Text.StringBuilder();
            for (int index = 0; index < 128 && pendingLog.TryDequeue(out string? message); index++)
                batch.AppendLine(message);
            if (batch.Length > 0)
            {
                rtbServerLog.AppendText(batch.ToString());
                rtbServerLog.SelectionStart = rtbServerLog.TextLength;
                rtbServerLog.ScrollToCaret();
            }

            Interlocked.Exchange(ref logDispatchQueued, 0);
            if (!pendingLog.IsEmpty)
                ScheduleLogDispatch();
        }

        // =========================
        // Connected Clients
        // =========================

        private void UpdateClients(string[] clients)
        {
            RunOnUI(() =>
            {
                string[] currentClients = server.GetConnectedClients();
                lstClients.BeginUpdate();
                try
                {
                    lstClients.Items.Clear();
                    lstClients.Items.AddRange(currentClients);
                }
                finally
                {
                    lstClients.EndUpdate();
                }

                lblClientCount.Text =
                    currentClients.Length.ToString();

                UpdateServerUI();
            });
        }

        // =========================
        // Update Server Status
        // =========================

        private void UpdateServerUI()
        {
            bool running = server.IsRunning;

            bool hasClients =
                server.GetConnectedClients().Length > 0;

            bool available = !busy && !shuttingDown;

            btnStartServer.Enabled =
                available && !running;

            btnStopServer.Enabled =
                available && running && !broadcasting;

            txtPort.Enabled =
                available && !running;

            btnBroadcast.Enabled =
                available && running &&
                hasClients && !broadcasting;

            txtBroadcastMessage.Enabled =
                btnBroadcast.Enabled;

            if (running)
            {
                lblServerStatus.Text = "● Server Online";

                lblServerStatus.ForeColor =
                    Color.FromArgb(49, 227, 128);
            }
            else
            {
                lblServerStatus.Text = "● Server Offline";

                lblServerStatus.ForeColor =
                    Color.FromArgb(255, 87, 87);
            }
        }

        // =========================
        // Graceful Shutdown
        // =========================

        private async void ServerForm_FormClosing(
            object? sender, FormClosingEventArgs e)
        {
            if (shuttingDown)
            {
                e.Cancel = true;
                return;
            }

            e.Cancel = true;
            shuttingDown = true;

            UpdateServerUI();

            try
            {
                while (busy || broadcasting)
                    await Task.Delay(50);

                await server.StopAsync();
            }
            catch (Exception ex)
            {
                AppendLog("Shutdown error: " + ex.Message);
            }
            finally
            {
                server.LogReceived -= AppendLog;
                server.ClientsChanged -= UpdateClients;

                FormClosing -= ServerForm_FormClosing;

                Close();
            }
        }
    }
}
