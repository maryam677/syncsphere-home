using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2
{
    public partial class main
    {
        private Label? notificationBadge;
        private CancellationTokenSource? notificationBadgeLifetime;
        private bool notificationBadgeRefreshing;
        private bool notificationBadgeRefreshRequested;

        private System.Windows.Forms.Timer?
            notificationBadgeTimer;

        private void InitializeNotificationBadge()
        {
            if (notificationBadge != null)
                return;

            notificationBadge = new Label
            {
                Size = new Size(24, 24),
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                Font = new Font(
                    "Segoe UI",
                    8,
                    FontStyle.Bold
                ),
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Visible = false,
                Cursor = Cursors.Hand
            };

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 24, 24);

                notificationBadge.Region =
                    new Region(path);
            }

            pnlHeader.Controls.Add(notificationBadge);

            notificationBadge.Click += (_, _) =>
            {
                btnNotifications.PerformClick();
            };

            btnNotifications.LocationChanged += (_, _) =>
            {
                UpdateNotificationBadgePosition();
            };

            btnNotifications.SizeChanged += (_, _) =>
            {
                UpdateNotificationBadgePosition();
            };

            UpdateNotificationBadgePosition();

            notificationBadgeLifetime = new CancellationTokenSource();
            notificationBadgeTimer =
                new System.Windows.Forms.Timer
                {
                    Interval = 5000
                };

            notificationBadgeTimer.Tick += (_, _) =>
            {
                RefreshNotificationBadge();
                if (pnlNotificationsMenu.Visible && !popupRefreshing)
                    LoadNotificationPopup();
            };

            Disposed += (_, _) =>
            {
                DisposeNotificationBadge();
            };

            NotificationService.NotificationsChanged -= OnNotificationsChanged;
            NotificationService.NotificationsChanged += OnNotificationsChanged;

            RefreshNotificationBadge();

            notificationBadgeTimer.Start();
        }

        private void OnNotificationsChanged(int userId)
        {
            if (userId > 0 && userId == UserSession.UserID)
                RefreshNotificationsUiSafe();
        }

        internal void RefreshNotificationsUiSafe()
        {
            UiThreadHelper.RunSafe(this, () =>
            {
                RefreshNotificationBadge(requireLatest: true);
                if (pnlNotificationsMenu.Visible)
                    LoadNotificationPopup();
            });
        }

        private void UpdateNotificationBadgePosition()
        {
            if (notificationBadge == null)
                return;

            Point position = pnlHeader.PointToClient(
                btnNotifications.PointToScreen(Point.Empty)
            );

            notificationBadge.Location = new Point(
                position.X + btnNotifications.Width - 14,
                Math.Max(0, position.Y - 5)
            );

            notificationBadge.BringToFront();
        }

        private async void RefreshNotificationBadge(bool requireLatest = false)
        {
            if (notificationBadge is null || notificationBadge.IsDisposed ||
                notificationBadgeLifetime is not { } lifetime)
                return;

            if (notificationBadgeRefreshing)
            {
                notificationBadgeRefreshRequested |= requireLatest;
                return;
            }

            CancellationToken token = lifetime.Token;
            notificationBadgeRefreshing = true;
            try
            {
                do
                {
                    notificationBadgeRefreshRequested = false;
                    int userId = UserSession.UserID;
                    int unreadCount = 0;
                    if (userId > 0)
                    {
                        try
                        {
                            object? result = await DatabaseHelper.ExecuteScalarAsync(
                                """
                                SELECT COUNT(*) FROM dbo.Notifications
                                WHERE UserID = @UserID AND IsRead = 0
                                """, token, new SqlParameter("@UserID", userId));
                            unreadCount = Convert.ToInt32(result);
                            unreadCount += (await NotificationService.GetUnsavedAsync(userId, token)).Count;
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine("Notification Badge Error: " + ex.Message);
                            unreadCount = SecurityNetworkingService.Instance.GetUnsavedNotificationsForUser(userId).Count;
                        }
                    }

                    if (token.IsCancellationRequested || IsDisposed || Disposing || notificationBadge.IsDisposed)
                        return;

                    if (userId != UserSession.UserID)
                        notificationBadgeRefreshRequested = true;
                    else if (!notificationBadgeRefreshRequested)
                    {
                        notificationBadge.Text = unreadCount > 99 ? "99+" : unreadCount.ToString();
                        notificationBadge.Visible = unreadCount > 0;
                        if (notificationBadge.Visible)
                            notificationBadge.BringToFront();
                    }
                }
                while (notificationBadgeRefreshRequested);
            }
            finally
            {
                notificationBadgeRefreshing = false;
            }
        }

        private void DisposeNotificationBadge()
        {
            NotificationService.NotificationsChanged -= OnNotificationsChanged;

            var lifetime = notificationBadgeLifetime;
            notificationBadgeLifetime = null;
            lifetime?.Cancel();
            lifetime?.Dispose();

            if (notificationBadgeTimer != null)
            {
                notificationBadgeTimer.Stop();

                notificationBadgeTimer.Dispose();

                notificationBadgeTimer = null;
            }
        }
    }
}