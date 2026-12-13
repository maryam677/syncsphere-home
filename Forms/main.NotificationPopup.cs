using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2
{
    public partial class main
    {
        private FlowLayoutPanel? notificationPopupList;
        private bool popupRefreshing;
        private bool popupRefreshRequested;

        private void InitializeNotificationPopup()
        {
            if (notificationPopupList != null)
                return;

            // Hide the old static notifications.
            foreach (Control control in pnlNotificationsMenu.Controls)
            {
                if (control != btnViewAllNotifications)
                {
                    control.Hide();
                }
            }

            // Popup title.
            Label title = new Label
            {
                Text = "Notifications",
                Font = new Font(
                    "Segoe UI", 11, FontStyle.Bold),
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(15, 12)
            };

            pnlNotificationsMenu.Controls.Add(title);

            // Dynamic notifications container.
            notificationPopupList = new FlowLayoutPanel
            {
                Location = new Point(12, 45),

                Size = new Size(
                    pnlNotificationsMenu.ClientSize.Width - 24,
                    Math.Max(
                        60,
                        btnViewAllNotifications.Top - 55)
                ),

                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,

                BackColor = Color.Transparent,

                Anchor = AnchorStyles.Top |
                         AnchorStyles.Left |
                         AnchorStyles.Right |
                         AnchorStyles.Bottom
            };

            pnlNotificationsMenu.Controls.Add(
                notificationPopupList);

            notificationPopupList.BringToFront();

            btnViewAllNotifications.BringToFront();
        }

        private async void LoadNotificationPopup()
        {
            InitializeNotificationPopup();
            if (notificationPopupList == null || notificationBadgeLifetime is not { } lifetime)
                return;

            popupRefreshRequested = true;
            if (popupRefreshing)
                return;

            popupRefreshing = true;
            CancellationToken token = lifetime.Token;
            try
            {
                while (popupRefreshRequested && pnlNotificationsMenu.Visible)
                {
                    popupRefreshRequested = false;
                    int userId = UserSession.UserID;
                    try
                    {
                        using DataTable? rows = userId > 0 ? await DatabaseHelper.ExecuteQueryAsync("""
                            SELECT TOP 3 NotificationID, Title, Message, IsRead
                            FROM dbo.Notifications WHERE UserID = @UserID
                            ORDER BY CreatedAt DESC, NotificationID DESC;
                            """, token, new SqlParameter("@UserID", userId)) : null;
                        var live = await NotificationService.GetUnsavedAsync(userId, token);
                        if (token.IsCancellationRequested || IsDisposed || !pnlNotificationsMenu.Visible)
                            return;
                        if (popupRefreshRequested || userId != UserSession.UserID)
                            continue;

                        RenderNotificationPopup(userId, rows, live);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("Notification popup error: " + ex.Message);
                        if (!token.IsCancellationRequested && !IsDisposed && !popupRefreshRequested &&
                            userId == UserSession.UserID && pnlNotificationsMenu.Visible)
                            RenderNotificationPopup(userId, null,
                                SecurityNetworkingService.Instance.GetUnsavedNotificationsForUser(userId), loadFailed: true);
                    }
                }
            }
            finally
            {
                popupRefreshing = false;
            }
        }

        private void RenderNotificationPopup(int userId, DataTable? rows,
            IReadOnlyList<NetworkNotificationEntry> live, bool loadFailed = false)
        {
            if (notificationPopupList == null)
                return;

            notificationPopupList.SuspendLayout();
            try
            {
                while (notificationPopupList.Controls.Count > 0)
                    notificationPopupList.Controls[0].Dispose();

                foreach (var item in live.Take(3))
                    AddNotificationPopupCard(item.Title, item.Message, false, userId, null, item);

                if (rows is not null)
                {
                    foreach (DataRow row in rows.Rows.Cast<DataRow>().Take(3 - notificationPopupList.Controls.Count))
                        AddNotificationPopupCard(row.Field<string>("Title") ?? "", row.Field<string>("Message") ?? "",
                            row.Field<bool>("IsRead"), userId, row.Field<int>("NotificationID"));
                }

                if (notificationPopupList.Controls.Count == 0)
                    notificationPopupList.Controls.Add(new Label
                    {
                        Text = loadFailed ? "Unable to load notifications." : "No notifications yet.",
                        ForeColor = loadFailed ? Color.OrangeRed : Color.Silver,
                        AutoSize = true,
                        Margin = new Padding(8, 15, 0, 0)
                    });
            }
            finally
            {
                notificationPopupList.ResumeLayout();
            }
        }

        private void AddNotificationPopupCard(
            string notificationTitle,
            string message,
            bool isRead, int userId, int? notificationId, NetworkNotificationEntry? live = null)
        {
            if (notificationPopupList == null)
                return;

            int cardWidth = Math.Max(
                100,
                notificationPopupList.ClientSize.Width - 24
            );

            Panel card = new WinFormsApp2.Controls.RoundedCard
            {
                Width = cardWidth,
                Height = 76,

                BackColor = isRead
                    ? Color.FromArgb(32, 38, 77)
                    : Color.FromArgb(48, 53, 100),

                Margin = new Padding(0, 0, 0, 6)
            };

            Label titleLabel = new Label
            {
                Text = notificationTitle,

                Font = new Font(
                    "Segoe UI", 9, FontStyle.Bold),

                ForeColor = Color.White,

                Location = new Point(8, 6),

                Size = new Size(cardWidth - 80, 20),

                AutoEllipsis = true
            };

            Label messageLabel = new Label
            {
                Text = message,

                Font = new Font("Segoe UI", 8),

                ForeColor = Color.Gainsboro,

                Location = new Point(8, 28),

                Size = new Size(cardWidth - 16, 40),

                AutoEllipsis = true
            };

            card.Controls.Add(titleLabel);
            card.Controls.Add(messageLabel);

            if (!isRead)
            {
                Label unreadDot = new Label
                {
                    Text = "●",

                    ForeColor = Color.MediumPurple,

                    AutoSize = true,

                    Location = new Point(
                        cardWidth - 72, 6)
                };

                card.Controls.Add(unreadDot);
            }

            var deleteButton = new Button
            {
                Text = "Delete",
                AccessibleName = "Delete notification",
                Font = new Font("Segoe UI", 8),
                BackColor = Color.FromArgb(65, 45, 105),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(cardWidth - 60, 3),
                Size = new Size(54, 24)
            };
            deleteButton.FlatAppearance.BorderSize = 0;
            deleteButton.Click += async (_, _) =>
            {
                deleteButton.Enabled = false;
                try
                {
                    await NotificationService.DeleteAsync(userId, notificationId, clearAll: false, live);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex);
                    if (!IsDisposed && userId == UserSession.UserID)
                        MessageBox.Show(this, "Unable to delete the notification. Please try again.",
                            "Notifications", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    if (!deleteButton.IsDisposed)
                        deleteButton.Enabled = true;
                }
            };
            card.Controls.Add(deleteButton);
            notificationPopupList.Controls.Add(card);
        }
    }
}