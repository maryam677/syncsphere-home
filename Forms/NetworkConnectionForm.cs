using System;
using System.Drawing;
using System.Windows.Forms;
using WinFormsApp2.classes;

namespace WinFormsApp2.Forms
{
    public partial class NetworkConnectionForm : Form
    {
        private CancellationTokenSource? connectionAttempt;

        public NetworkConnectionForm()
        {
            InitializeComponent();
            MinimumSize = SizeFromClientSize(ClientSize);
            DoubleBuffered = true;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this);
            if (System.ComponentModel.LicenseManager.UsageMode == System.ComponentModel.LicenseUsageMode.Designtime)
                return;
            SubscribeToServiceEvents();
            Disposed += (_, _) => Unsubscribe();
            SyncInitialState();
        }

        private void MessageKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            btnSend.PerformClick();
        }

        private void SubscribeToServiceEvents()
        {
            TcpClientService.Instance.ConnectionStatusChanged += OnConnectionStatusChanged;
            TcpClientService.Instance.LogAdded += OnLogAdded;
        }

        private void SyncInitialState()
        {
            bool connected = TcpClientService.Instance.IsConnected;
            txtServerIP.Text = TcpClientService.Instance.CurrentServerIP;
            txtPort.Text = TcpClientService.Instance.CurrentPort.ToString();
            UpdateConnectionUI();

            if (!connected)
                AppendLog("Waiting for connection...");
        }

        private async void BtnConnect_Click(object? sender, EventArgs e)
        {
            string ip = txtServerIP.Text.Trim();
            if (string.IsNullOrWhiteSpace(ip))
            {
                MessageBox.Show("Please enter the Server IP Address.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!int.TryParse(txtPort.Text.Trim(), out int port) || port < 1 || port > 65535)
            {
                MessageBox.Show("Please enter a valid Port Number (1 - 65535).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (connectionAttempt != null)
                return;

            using var attempt = new CancellationTokenSource();
            connectionAttempt = attempt;
            UpdateConnectionUI();
            try
            {
                var network = NetworkManager.Instance;
                if (!network.IsConnected)
                    await network.ConnectAsync(ip, port, attempt.Token);

                attempt.Token.ThrowIfCancellationRequested();
                if (CanAuthenticate())
                {
                    using var prompt = new Form
                    {
                        Text = "Authenticate Smart Home Server",
                        ClientSize = new Size(380, 125),
                        StartPosition = FormStartPosition.CenterParent,
                        FormBorderStyle = FormBorderStyle.FixedDialog,
                        MaximizeBox = false,
                        MinimizeBox = false,
                        ShowInTaskbar = false
                    };
                    var account = new Label { Text = UserSession.Email, Bounds = new Rectangle(12, 14, 356, 22) };
                    var password = new TextBox
                    {
                        UseSystemPasswordChar = true,
                        AccessibleName = "Account password",
                        PlaceholderText = "Account password",
                        Bounds = new Rectangle(12, 42, 356, 24)
                    };
                    var signIn = new Button
                    {
                        Text = "Sign in", DialogResult = DialogResult.OK, Bounds = new Rectangle(198, 82, 80, 28)
                    };
                    var cancel = new Button
                    {
                        Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(288, 82, 80, 28)
                    };
                    prompt.Controls.AddRange(new Control[] { account, password, signIn, cancel });
                    prompt.ActiveControl = password;
                    prompt.AcceptButton = signIn;
                    prompt.CancelButton = cancel;
                    WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(prompt, popup: true);
                    if (prompt.ShowDialog(this) == DialogResult.OK)
                    {
                        Task authentication;
                        try
                        {
                            authentication = network.AuthenticateAsync(password.Text, attempt.Token);
                        }
                        finally
                        {
                            password.Clear();
                        }

                        await authentication;
                    }
                }
            }
            catch (Exception) when (attempt.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (!attempt.IsCancellationRequested)
            {
                MessageBox.Show(this, ex.Message, "Network Connection", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                connectionAttempt = null;
                if (!IsDisposed)
                    UpdateConnectionUI();
            }
        }

        private async void BtnDisconnect_Click(object? sender, EventArgs e)
        {
            connectionAttempt?.Cancel();
            await TcpClientService.Instance.DisconnectAsync();
        }

        private async void BtnPing_Click(object? sender, EventArgs e)
        {
            if (!TcpClientService.Instance.IsConnected) return;
            try
            {
                await TcpClientService.Instance.SendAsync(new NetworkMessage { Type = "PING" });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ping failed:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            string rawText = txtMessage.Text.Trim();
            if (string.IsNullOrWhiteSpace(rawText))
            {
                MessageBox.Show("Please enter a message before sending.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!TcpClientService.Instance.IsConnected)
            {
                MessageBox.Show("You are not connected to the server.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                var msg = new NetworkMessage
                {
                    Type = "MESSAGE",
                    RequestId = Guid.NewGuid().ToString("N")[..6],
                    Message = rawText,
                    Content = rawText
                };

                await TcpClientService.Instance.SendAsync(msg);
                txtMessage.Clear();
                txtMessage.Focus();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to send message:\n{ex.Message}", "Send Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool CanAuthenticate()
        {
            var client = TcpClientService.Instance;
            return UserSession.IsLoggedIn && client.IsConnected && !client.IsAuthenticated &&
                TcpClientService.IsLoopbackAddress(client.CurrentServerIP);
        }

        private void OnConnectionStatusChanged(bool isConnected, string statusText)
        {
            UiThreadHelper.RunSafe(this, UpdateConnectionUI);
        }

        private void UpdateConnectionUI()
        {
            var client = TcpClientService.Instance;
            bool connected = client.IsConnected;
            bool canAuthenticate = CanAuthenticate();
            lblConnectionStatus.Text = $"● {client.ConnectionStatus}";
            lblConnectionStatus.ForeColor = client.IsAuthenticated ? Color.FromArgb(49, 227, 128) :
                connected ? Color.Gold : Color.FromArgb(235, 87, 87);

            btnConnect.Text = canAuthenticate ? "Sign in" : "Connect";
            btnConnect.Enabled = connectionAttempt == null && (!connected || canAuthenticate);
            txtServerIP.Enabled = !connected && connectionAttempt == null;
            txtPort.Enabled = txtServerIP.Enabled;

            btnDisconnect.Enabled = connected || connectionAttempt != null;
            btnSend.Enabled = connected;
            btnPing.Enabled = connected;
        }

        private void OnLogAdded(string message)
        {
            UiThreadHelper.RunSafe(this, () => AppendLog(message));
        }

        private void AppendLog(string message)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            rtbActivityLog.AppendText($"[{timestamp}] {message}{Environment.NewLine}");
            rtbActivityLog.ScrollToCaret();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            connectionAttempt?.Cancel();
            Unsubscribe();
        }

        private void Unsubscribe()
        {
            TcpClientService.Instance.ConnectionStatusChanged -= OnConnectionStatusChanged;
            TcpClientService.Instance.LogAdded -= OnLogAdded;
        }
    }
}
