
using System;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.UserControls
{
    public partial class NotificationsControl : UserControl
    {
        private readonly Button btnClearAll = new();
        private readonly System.Windows.Forms.Timer pollTimer = new() { Interval = 5000 };
        private bool clearing;
        private bool hasNotifications;
        private (int Id, bool IsRead)[] renderedRows = [];
        private NetworkNotificationEntry[] renderedLive = [];
        private int renderedUserId = -1;
        private bool renderedUnreadOnly;
        private bool showUnreadOnly = false;
        private CancellationTokenSource? refreshLifetime;
        private bool refreshRunning;
        private bool refreshRequested;
        private bool showRefreshErrors;

        private readonly Color unreadColor =
            Color.FromArgb(42, 32, 75);

        private readonly Color readColor =
            Color.FromArgb(29, 23, 53);

        private readonly Color purpleColor =
            Color.FromArgb(112, 72, 220);

        private readonly ToolTip networkToolTip = new();

        public NotificationsControl()
        {
            InitializeComponent();

            DoubleBuffered = true;

            InitializeNotificationsUI();

            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
                return;

            refreshLifetime = new CancellationTokenSource();
            SubscribeToLiveNotifications();

            UpdateNetworkStatusSubtitle();

            pollTimer.Tick += (_, _) =>
            {
                if (!refreshRunning)
                    RefreshNotifications(silentOnError: true);
            };
            Load += (_, _) =>
            {
                RefreshNotifications();
                pollTimer.Start();
            };
        }

        private void SubscribeToLiveNotifications()
        {
            SecurityNetworkingService.Instance.Initialize();
            SecurityNetworkingService.Instance.ConnectionStatusChanged += OnNetworkConnectionStatusChanged;
            SecurityNetworkingService.Instance.ConnectionErrorOccurred += OnNetworkConnectionErrorOccurred;
            NotificationService.NotificationsChanged += OnNotificationsChanged;
            Disposed += OnNotificationsControlDisposed;
        }

        private void OnNotificationsControlDisposed(object? sender, EventArgs e)
        {
            Disposed -= OnNotificationsControlDisposed;
            SecurityNetworkingService.Instance.ConnectionStatusChanged -= OnNetworkConnectionStatusChanged;
            SecurityNetworkingService.Instance.ConnectionErrorOccurred -= OnNetworkConnectionErrorOccurred;
            NotificationService.NotificationsChanged -= OnNotificationsChanged;
            pollTimer.Dispose();
            networkToolTip.Dispose();
            var lifetime = refreshLifetime;
            refreshLifetime = null;
            lifetime?.Cancel();
            lifetime?.Dispose();
        }

        private void OnNotificationsChanged(int userId)
        {
            if (userId > 0 && userId == UserSession.UserID)
            {
                UiThreadHelper.RunSafe(this, () => RefreshNotifications(silentOnError: true));
            }
        }

        private void OnNetworkConnectionStatusChanged(bool isConnected, string statusText)
        {
            UiThreadHelper.RunSafe(this, UpdateNetworkStatusSubtitle);
        }

        private void OnNetworkConnectionErrorOccurred(NetworkErrorInfo error)
        {
            UiThreadHelper.RunSafe(this, UpdateNetworkStatusSubtitle);
        }

        private void UpdateNetworkStatusSubtitle()
        {
            if (IsDisposed || Disposing)
                return;

            bool connected = SecurityNetworkingService.Instance.IsConnected;
            string? lastError = SecurityNetworkingService.Instance.LastConnectionError;

            lblSubtitle.Text = connected
                ? "Manage your smart home alerts and updates · Live sync connected"
                : "Manage your smart home alerts and updates · Server offline";

            string tip = connected
                ? "Connected to Smart Home Server for live broadcasts and security alerts."
                : string.IsNullOrWhiteSpace(lastError)
                    ? "Server disconnected. Stored notifications from the database are still available."
                    : $"Server offline · {lastError}";

            networkToolTip.SetToolTip(lblSubtitle, tip);
        }

        // ==============================
        // Initialize UI
        // ==============================

        private void InitializeNotificationsUI()
        {
            btnClearAll.Text = "Clear All";
            btnClearAll.Size = new Size(120, 35);
            btnClearAll.Location = new Point(255, 110);
            btnClearAll.FlatStyle = FlatStyle.Flat;
            btnClearAll.FlatAppearance.BorderSize = 0;
            btnClearAll.BackColor = Color.FromArgb(65, 45, 105);
            btnClearAll.ForeColor = Color.White;
            btnClearAll.Enabled = false;
            btnClearAll.TabIndex = 5;
            btnClearAll.Click += ClearAll_Click;
            Controls.Add(btnClearAll);

            pnlNotification1.Visible = false;
            pnlNotification2.Visible = false;
            pnlNotification3.Visible = false;
            pnlNotification4.Visible = false;

            flpNotifications.Visible = true;
            flpNotifications.AutoScroll = true;
            flpNotifications.WrapContents = false;

            flpNotifications.FlowDirection =
                FlowDirection.TopDown;

            flpNotifications.BringToFront();

            flpNotifications.Resize += (s, e) =>
            {
                ResizeNotificationCards();
            };
        }

        // ==============================
        // Load Notifications
        // ==============================

        private async void RefreshNotifications(bool silentOnError = false)
        {
            if (refreshLifetime is not { } lifetime || IsDisposed || Disposing)
                return;

            refreshRequested = true;
            showRefreshErrors |= !silentOnError;
            UpdateFilterAppearance();
            if (refreshRunning)
                return;

            CancellationToken token = lifetime.Token;
            refreshRunning = true;
            try
            {
                while (refreshRequested && !token.IsCancellationRequested)
                {
                    refreshRequested = false;
                    int userId = UserSession.UserID;
                    try
                    {
                        using DataTable? rows = userId > 0 ? await DatabaseHelper.ExecuteQueryAsync(
                            """
                            SELECT NotificationID, Title, Message, NotificationType, IsRead, CreatedAt
                            FROM dbo.Notifications
                            WHERE UserID = @UserID
                            ORDER BY CreatedAt DESC, NotificationID DESC
                            """, token, new SqlParameter("@UserID", userId)) : null;

                        var live = await NotificationService.GetUnsavedAsync(userId, token);
                        if (token.IsCancellationRequested || IsDisposed || Disposing)
                            return;
                        if (refreshRequested || userId != UserSession.UserID)
                        {
                            refreshRequested = true;
                            continue;
                        }

                        RenderNotifications(rows, live, userId);
                        showRefreshErrors = false;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested || IsDisposed || Disposing)
                            return;

                        System.Diagnostics.Debug.WriteLine("Notifications load error: " + ex.Message);
                        if (refreshRequested || userId != UserSession.UserID)
                            continue;
                        RenderNotifications(null,
                            SecurityNetworkingService.Instance.GetUnsavedNotificationsForUser(userId), userId);
                        if (showRefreshErrors)
                        {
                            showRefreshErrors = false;
                            MessageBox.Show(this, "Unable to load notifications.\n" + ex.Message,
                                "Notifications Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            }
            finally
            {
                refreshRunning = false;
            }
        }

        private void RenderNotifications(DataTable? rows, IReadOnlyList<NetworkNotificationEntry> live, int userId)
        {
            var rowStates = rows?.Rows.Cast<DataRow>()
                .Select(row => (row.Field<int>("NotificationID"), row.Field<bool>("IsRead"))).ToArray() ?? [];
            if (renderedUserId == userId && renderedUnreadOnly == showUnreadOnly &&
                renderedRows.SequenceEqual(rowStates) && renderedLive.SequenceEqual(live))
                return;

            renderedUserId = userId;
            renderedUnreadOnly = showUnreadOnly;
            renderedRows = rowStates;
            renderedLive = live.ToArray();
            int scrollOffset = -flpNotifications.AutoScrollPosition.Y;
            flpNotifications.SuspendLayout();
            try
            {
                ClearNotificationCards();
                int unreadCount = live.Count;
                foreach (NetworkNotificationEntry item in live)
                    flpNotifications.Controls.Add(CreateLiveNotificationCard(item, userId));

                if (rows is not null)
                {
                    foreach (DataRow row in rows.Rows)
                    {
                        bool isRead = Convert.ToBoolean(row["IsRead"]);
                        if (!isRead)
                            unreadCount++;
                        if (!showUnreadOnly || !isRead)
                            flpNotifications.Controls.Add(CreateNotificationCard(row, userId));
                    }
                }

                hasNotifications = live.Count > 0 || rows?.Rows.Count > 0;
                btnClearAll.Enabled = hasNotifications && !clearing && userId > 0;
                btnUnread.Text = $"Unread ({unreadCount})";
                btnMarkAllRead.Enabled = unreadCount > 0;
                if (flpNotifications.Controls.Count == 0)
                    ShowEmptyMessage();
                ResizeNotificationCards();
            }
            finally
            {
                flpNotifications.ResumeLayout();
                flpNotifications.AutoScrollPosition = new Point(0, scrollOffset);
            }
        }

        private void UpdateFilterAppearance()
        {
            Color inactive = Color.FromArgb(48, 39, 76);
            btnAll.BackColor = showUnreadOnly ? inactive : purpleColor;
            btnUnread.BackColor = showUnreadOnly ? purpleColor : inactive;
        }

        private Panel CreateLiveNotificationCard(NetworkNotificationEntry entry, int userId)
        {
            Panel card = new Panel
            {
                Width = GetCardWidth(),
                Height = 110,
                BackColor = unreadColor,
                Margin = new Padding(5, 5, 5, 12),
                Cursor = Cursors.Hand
            };

            Panel indicator = new Panel
            {
                Size = new Size(5, 76),
                Location = new Point(10, 17),
                BackColor = GetNotificationColor(entry.NotificationType)
            };
            card.Controls.Add(indicator);

            Label lblCardTitle = new Label
            {
                Text = entry.Title,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(28, 12),
                Size = new Size(Math.Max(1, card.Width - 118), 26),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };

            Label lblCardMessage = new Label
            {
                Text = entry.Message,
                Font = new Font("Segoe UI", 10),
                ForeColor = Color.Gainsboro,
                Location = new Point(28, 40),
                Size = new Size(Math.Max(1, card.Width - 118), 38),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };

            Label lblCardTime = new Label
            {
                Text = $"{entry.NotificationType} (Live)  •  " +
                    entry.Timestamp.ToString("dd MMM yyyy, hh:mm tt"),
                Font = new Font("Segoe UI", 9),
                ForeColor = Color.Silver,
                Location = new Point(28, 82),
                Size = new Size(Math.Max(1, card.Width - 118), 22),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };

            Label unreadDot = new Label
            {
                Text = "●",
                Font = new Font("Segoe UI", 12),
                ForeColor = Color.MediumPurple,
                Size = new Size(22, 25),
                Location = new Point(card.Width - 95, 10),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };

            card.Controls.Add(lblCardTitle);
            card.Controls.Add(lblCardMessage);
            card.Controls.Add(lblCardTime);
            card.Controls.Add(unreadDot);

            ApplyRoundedNotificationCard(card);
            card.Resize += (_, _) => ApplyRoundedNotificationCard(card);

            AddDeleteButton(card, userId, null, entry);
            return card;
        }

        // ==============================
        // Create Dynamic Card
        // ==============================

        private Panel CreateNotificationCard(
            DataRow row, int userId)
        {
            int notificationID =
                Convert.ToInt32(
                    row["NotificationID"]
                );

            string title =
                Convert.ToString(row["Title"]) ?? "";

            string message =
                Convert.ToString(row["Message"]) ?? "";

            string type =
                Convert.ToString(
                    row["NotificationType"]
                ) ?? "";

            bool isRead =
                Convert.ToBoolean(row["IsRead"]);

            DateTime createdAt =
                Convert.ToDateTime(row["CreatedAt"]);

            Panel card = new Panel
            {
                Width = GetCardWidth(),
                Height = 110,

                BackColor = isRead
                    ? readColor
                    : unreadColor,

                Margin = new Padding(5, 5, 5, 12),

                Cursor = Cursors.Hand
            };

            // Notification indicator

            Panel indicator = new Panel
            {
                Size = new Size(5, 76),

                Location = new Point(10, 17),

                BackColor =
                    GetNotificationColor(type)
            };

            card.Controls.Add(indicator);

            // Title

            Label lblTitle = new Label
            {
                Text = title,

                Font = new Font(
                    "Segoe UI",
                    12,
                    FontStyle.Bold
                ),

                ForeColor = Color.White,

                Location = new Point(28, 12),

                Size = new Size(
                    Math.Max(1, card.Width - 118),
                    26
                ),

                AutoEllipsis = true,

                Anchor = AnchorStyles.Top |
                         AnchorStyles.Left |
                         AnchorStyles.Right,

                Cursor = Cursors.Hand
            };

            // Message

            Label lblMessage = new Label
            {
                Text = message,

                Font = new Font(
                    "Segoe UI",
                    10
                ),

                ForeColor = Color.Gainsboro,

                Location = new Point(28, 40),

                Size = new Size(
                    Math.Max(1, card.Width - 118),
                    38
                ),

                AutoEllipsis = true,

                Anchor = AnchorStyles.Top |
                         AnchorStyles.Left |
                         AnchorStyles.Right,

                Cursor = Cursors.Hand
            };

            // Time and Type

            Label lblTime = new Label
            {
                Text =
                    $"{type}  •  " +
                    createdAt.ToString(
                        "dd MMM yyyy, hh:mm tt"
                    ),

                Font = new Font(
                    "Segoe UI",
                    9
                ),

                ForeColor = Color.Silver,

                Location = new Point(28, 82),

                Size = new Size(
                    Math.Max(1, card.Width - 118),
                    22
                ),

                AutoEllipsis = true,

                Anchor = AnchorStyles.Top |
                         AnchorStyles.Left |
                         AnchorStyles.Right,

                Cursor = Cursors.Hand
            };

            card.Controls.Add(lblTitle);
            card.Controls.Add(lblMessage);
            card.Controls.Add(lblTime);

            // Unread indicator

            if (!isRead)
            {
                Label unreadDot = new Label
                {
                    Text = "●",

                    Font = new Font(
                        "Segoe UI",
                        12
                    ),

                    ForeColor = Color.MediumPurple,

                    Size = new Size(22, 25),

                    Location = new Point(
                        card.Width - 95,
                        10
                    ),

                    Anchor = AnchorStyles.Top |
                             AnchorStyles.Right,

                    Cursor = Cursors.Hand
                };

                card.Controls.Add(unreadDot);
            }

            // GDI+ Rounded Corners

            ApplyRoundedNotificationCard(card);

            card.Resize += (s, e) =>
            {
                ApplyRoundedNotificationCard(card);
            };

            // Click to mark as read

            EventHandler markRead = (s, e) =>
            {
                if (!isRead)
                {
                    MarkNotificationAsRead(notificationID, userId);
                }
            };

            card.Click += markRead;

            foreach (Control control in card.Controls)
            {
                control.Click += markRead;
            }

            AddDeleteButton(card, userId, notificationID, null);
            return card;
        }

        // ==============================
        // GDI+ Rounded Corners
        // ==============================

        private void ApplyRoundedNotificationCard(
            Panel panel)
        {
            if (panel.Width < 2 ||
                panel.Height < 2)
                return;

            int diameter = Math.Min(
                24,
                Math.Min(
                    panel.Width,
                    panel.Height
                )
            );

            using GraphicsPath path =
                new GraphicsPath();

            path.AddArc(
                0, 0,
                diameter, diameter,
                180, 90
            );

            path.AddArc(
                panel.Width - diameter,
                0,
                diameter, diameter,
                270, 90
            );

            path.AddArc(
                panel.Width - diameter,
                panel.Height - diameter,
                diameter, diameter,
                0, 90
            );

            path.AddArc(
                0,
                panel.Height - diameter,
                diameter, diameter,
                90, 90
            );

            path.CloseFigure();

            Region? oldRegion = panel.Region;

            panel.Region = new Region(path);

            oldRegion?.Dispose();
        }

        // ==============================
        // Notification Type Colors
        // ==============================

        private Color GetNotificationColor(
            string type)
        {
            switch (type.Trim().ToLowerInvariant())
            {
                case "security":
                    return Color.OrangeRed;

                case "device":
                case "lighting":
                    return Color.MediumPurple;

                case "energy":
                    return Color.Gold;

                case "automation":
                    return Color.LimeGreen;

                case "system":
                    return Color.DeepSkyBlue;

                default:
                    return Color.Silver;
            }
        }

        private void AddDeleteButton(Panel card, int userId, int? notificationId, NetworkNotificationEntry? live)
        {
            var button = new Button
            {
                Text = "Delete",
                AccessibleName = "Delete notification",
                Size = new Size(66, 28),
                Location = new Point(card.Width - 76, 10),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(65, 45, 105),
                ForeColor = Color.White
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += async (_, _) =>
            {
                button.Enabled = false;
                await DeleteNotificationsAsync(userId, notificationId, clearAll: false, live);
                if (!button.IsDisposed)
                    button.Enabled = true;
            };
            card.Controls.Add(button);
        }

        private async void ClearAll_Click(object? sender, EventArgs e)
        {
            int userId = UserSession.UserID;
            if (clearing || userId <= 0 || !hasNotifications)
                return;

            if (MessageBox.Show(this, "Delete all notifications for your account?", "Clear All Notifications",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            clearing = true;
            btnClearAll.Enabled = false;
            try
            {
                await DeleteNotificationsAsync(userId, null, clearAll: true);
            }
            finally
            {
                clearing = false;
                if (!IsDisposed)
                    btnClearAll.Enabled = hasNotifications && UserSession.IsLoggedIn;
            }
        }

        private async Task DeleteNotificationsAsync(int userId, int? notificationId, bool clearAll,
            NetworkNotificationEntry? live = null)
        {
            try
            {
                await NotificationService.DeleteAsync(userId, notificationId, clearAll, live);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (!IsDisposed && userId == UserSession.UserID)
                    MessageBox.Show(this, "Unable to delete notifications. Please try again.",
                        "Notifications", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void MarkNotificationAsRead(int notificationId, int userId)
        {
            if (userId <= 0 || userId != UserSession.UserID)
                return;
            try
            {
                await DatabaseHelper.ExecuteNonQueryAsync("""
                    UPDATE dbo.Notifications SET IsRead = 1
                    WHERE NotificationID = @NotificationID AND UserID = @UserID AND IsRead = 0;
                    """, CancellationToken.None, new SqlParameter("@NotificationID", notificationId),
                    new SqlParameter("@UserID", userId));
                NotificationService.NotifyNotificationsChanged(userId);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && userId == UserSession.UserID)
                    MessageBox.Show(this, ex.Message, "Notification Error");
            }
        }

        private async void btnMarkAllRead_Click(object sender, EventArgs e)
        {
            int userId = UserSession.UserID;
            if (userId <= 0)
                return;
            try
            {
                btnMarkAllRead.Enabled = false;
                await DatabaseHelper.ExecuteNonQueryAsync("""
                    UPDATE dbo.Notifications SET IsRead = 1 WHERE UserID = @UserID AND IsRead = 0;
                    """, CancellationToken.None, new SqlParameter("@UserID", userId));

                if (userId == UserSession.UserID)
                {
                    SecurityNetworkingService.Instance.ClearUnsavedNotifications();
                    showUnreadOnly = false;
                }
                NotificationService.NotifyNotificationsChanged(userId);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && userId == UserSession.UserID)
                {
                    btnMarkAllRead.Enabled = true;
                    MessageBox.Show(this, ex.Message, "Notification Error");
                }
            }
        }

        // ==============================
        // Filters
        // ==============================

        private void btnAll_Click(
            object sender,
            EventArgs e)
        {
            showUnreadOnly = false;

            RefreshNotifications();
        }

        private void btnUnread_Click(
            object sender,
            EventArgs e)
        {
            showUnreadOnly = true;

            RefreshNotifications();
        }

        // ==============================
        // Empty State
        // ==============================

        private void ShowEmptyMessage()
        {
            Label lblEmpty = new Label
            {
                Text = showUnreadOnly
                    ? "No unread notifications."
                    : "No notifications yet.",

                ForeColor = Color.Silver,

                Font = new Font(
                    "Segoe UI",
                    12
                ),

                AutoSize = false,

                Width = GetCardWidth(),

                Height = 80,

                TextAlign =
                    ContentAlignment.MiddleCenter
            };

            flpNotifications.Controls.Add(
                lblEmpty
            );
        }

        // ==============================
        // Resize Cards
        // ==============================

        private int GetCardWidth()
        {
            return Math.Max(
                100,
                flpNotifications.ClientSize.Width
                - SystemInformation.VerticalScrollBarWidth
                - 20
            );
        }

        private void ResizeNotificationCards()
        {
            foreach (
                Control control
                in flpNotifications.Controls)
            {
                control.Width = GetCardWidth();
            }
        }

        // ==============================
        // Clear Old Dynamic Cards
        // ==============================

        private void ClearNotificationCards()
        {
            while (
                flpNotifications.Controls.Count > 0)
            {
                Control control =
                    flpNotifications.Controls[0];

                flpNotifications.Controls.Remove(
                    control
                );

                control.Dispose();
            }
        }
    }
}
