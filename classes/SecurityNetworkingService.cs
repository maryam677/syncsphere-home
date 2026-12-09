using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WinFormsApp2.classes
{
    public sealed record SecurityAlertPayload(
        string Title,
        string Message,
        string Severity,
        string EventType,
        string? Action = null,
        int? ZoneId = null,
        string? ZoneName = null,
        int? DeviceId = null,
        string? Status = null,
        DateTime? Timestamp = null,
        string? RequestId = null,
        bool PersistedToDatabase = false,
        bool PersistedToNotifications = false)
    {
        public DateTime EffectiveTimestamp => Timestamp ?? DateTime.Now;
    }

    public sealed record BroadcastMessagePayload(
        string Title,
        string Message,
        string NotificationType,
        DateTime Timestamp,
        bool PersistedToNotifications = false);

    public sealed record DeviceUpdatePayload(
        int? DeviceId,
        int? RoomId,
        string? RoomName,
        string? DeviceName,
        bool? IsOn,
        bool? IsOnline,
        string? Action,
        string? Status,
        string? Message,
        DateTime Timestamp,
        string? RequestId = null,
        bool PersistedToDatabase = false,
        bool PersistedToNotifications = false);

    public sealed record NetworkNotificationEntry(
        string Title,
        string Message,
        string NotificationType,
        DateTime Timestamp,
        bool PersistedToDatabase,
        string SourceMessageType);

    public sealed record NetworkSendResult(
        bool Sent,
        string? ErrorMessage = null,
        string? RequestId = null);

    public sealed record NetworkErrorInfo(
        string Context,
        string Message,
        DateTime Timestamp);

    /// <summary>
    /// Centralized message handler and integration coordinator for Security Alerts,
    /// Server Broadcasts, Notifications, and Room Device Updates.
    /// Uses the shared <see cref="TcpClientService"/> via <see cref="NetworkManager"/>
    /// without opening separate TCP connections per page.
    /// </summary>
    public sealed class SecurityNetworkingService
    {
        private static readonly Lazy<SecurityNetworkingService> _instance =
            new(() => new SecurityNetworkingService());

        public static SecurityNetworkingService Instance => _instance.Value;

        private const int MaxOutboundRequestHistory = 200;
        private const int MaxLiveNotifications = 30;

        private readonly object _lifecycleLock = new();
        private readonly object _stateLock = new();
        private readonly SemaphoreSlim _incomingLock = new(1, 1);

        private readonly Queue<string> _outboundRequestQueue = new();
        private readonly HashSet<string> _outboundRequestIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<NetworkNotificationEntry> _recentNotifications = new();

        private bool _initialized;
        private string _connectionStatus = "Disconnected";
        private string? _lastConnectionError;

        public bool IsInitialized
        {
            get
            {
                lock (_lifecycleLock)
                    return _initialized;
            }
        }

        public bool IsConnected => NetworkManager.Instance.IsConnected;

        public string ConnectionStatus
        {
            get
            {
                lock (_stateLock)
                    return _connectionStatus;
            }
        }

        public string? LastConnectionError
        {
            get
            {
                lock (_stateLock)
                    return _lastConnectionError;
            }
        }

        public event Action<SecurityAlertPayload>? SecurityAlertReceived;
        public event Action<BroadcastMessagePayload>? BroadcastReceived;
        public event Action<DeviceUpdatePayload>? DeviceUpdateReceived;
        public event Action<NetworkNotificationEntry>? NetworkNotificationReceived;
        public event Action<bool, string>? ConnectionStatusChanged;
        public event Action<NetworkErrorInfo>? ConnectionErrorOccurred;

        private SecurityNetworkingService() { }

        /// <summary>
        /// Attaches handlers once to the shared <see cref="TcpClientService"/> instance.
        /// Safe to call multiple times.
        /// </summary>
        public void Initialize()
        {
            lock (_lifecycleLock)
            {
                if (_initialized)
                    return;

                NetworkManager.Instance.StructuredMessageReceived += OnStructuredMessageReceived;
                NetworkManager.Instance.ConnectionStatusChanged += OnConnectionStatusChanged;
                NetworkManager.Instance.Client.LogAdded += OnClientLogAdded;

                _initialized = true;
            }

            lock (_stateLock)
            {
                _connectionStatus = NetworkManager.Instance.IsConnected ? "Connected" : "Disconnected";
            }
        }

        /// <summary>
        /// Detaches handlers cleanly during application shutdown.
        /// </summary>
        public void Shutdown()
        {
            lock (_lifecycleLock)
            {
                if (!_initialized)
                    return;

                NetworkManager.Instance.StructuredMessageReceived -= OnStructuredMessageReceived;
                NetworkManager.Instance.ConnectionStatusChanged -= OnConnectionStatusChanged;
                NetworkManager.Instance.Client.LogAdded -= OnClientLogAdded;

                _initialized = false;
            }
        }

        public IReadOnlyList<NetworkNotificationEntry> GetRecentUnsavedNotifications(int maxCount = 20)
        {
            lock (_stateLock)
            {
                return _recentNotifications
                    .Where(item => !item.PersistedToDatabase)
                    .Take(Math.Max(0, maxCount))
                    .ToArray();
            }
        }

        public IReadOnlyList<NetworkNotificationEntry> GetRecentNetworkNotifications(int maxCount = 20)
        {
            lock (_stateLock)
            {
                return _recentNotifications
                    .Take(Math.Max(0, maxCount))
                    .ToArray();
            }
        }

        public void ClearUnsavedNotifications()
        {
            lock (_stateLock)
            {
                _recentNotifications.RemoveAll(item => !item.PersistedToDatabase);
            }
        }

        public void ReportConnectionError(string context, string errorMessage)
        {
            if (string.IsNullOrWhiteSpace(errorMessage))
                return;

            string trimmedContext = string.IsNullOrWhiteSpace(context) ? "Network" : context.Trim();
            string trimmedError = errorMessage.Trim();

            lock (_stateLock)
            {
                _lastConnectionError = trimmedError;
            }

            System.Diagnostics.Debug.WriteLine($"[SecurityNetworkingService] {trimmedContext}: {trimmedError}");

            SafeInvoke(ConnectionErrorOccurred, new NetworkErrorInfo(trimmedContext, trimmedError, DateTime.Now));
        }

        // ==========================================
        // OUTBOUND SENDERS (SHARED TcpClientService)
        // ==========================================

        public async Task<NetworkSendResult> SendSecurityAlertAsync(
            SecurityAlertPayload alert,
            CancellationToken cancellationToken = default)
        {
            if (alert == null)
                return new NetworkSendResult(false, "Security alert payload was empty.");

            string requestId = string.IsNullOrWhiteSpace(alert.RequestId)
                ? Guid.NewGuid().ToString("N")[..8]
                : alert.RequestId.Trim();

            string severity = NormalizeSeverity(alert.Severity, alert.EventType, alert.Action);
            string eventType = string.IsNullOrWhiteSpace(alert.EventType) ? "SecurityAlert" : alert.EventType.Trim();
            string title = string.IsNullOrWhiteSpace(alert.Title) ? BuildSecurityTitle(eventType, alert.ZoneName) : alert.Title.Trim();
            string body = string.IsNullOrWhiteSpace(alert.Message) ? title : alert.Message.Trim();

            if (!IsConnected)
            {
                const string offlineMsg = "Server is disconnected. Security event was saved locally.";
                ReportConnectionError("Security Alert", offlineMsg);
                return new NetworkSendResult(false, offlineMsg, requestId);
            }

            var message = new NetworkMessage
            {
                Type = "SECURITY_ALERT",
                RequestId = requestId,
                Title = title,
                Message = body,
                Content = body,
                Severity = severity,
                EventType = eventType,
                Action = alert.Action,
                ZoneId = alert.ZoneId,
                ZoneName = alert.ZoneName,
                DeviceId = alert.DeviceId,
                Status = alert.Status,
                Timestamp = alert.EffectiveTimestamp.ToString("O")
            };

            RememberOutboundRequestId(requestId);

            return await SendViaSharedClientAsync(message, "Security Alert", cancellationToken)
                .ConfigureAwait(false);
        }

        public async Task<NetworkSendResult> SendDeviceUpdateAsync(
            int deviceId,
            int? roomId,
            string? deviceName,
            bool isOn,
            bool isOnline = true,
            string? action = null,
            string? message = null,
            CancellationToken cancellationToken = default)
        {
            string requestId = Guid.NewGuid().ToString("N")[..8];

            if (!IsConnected)
            {
                const string offlineMsg = "Server is disconnected. Device update was saved locally.";
                ReportConnectionError("Device Update", offlineMsg);
                return new NetworkSendResult(false, offlineMsg, requestId);
            }

            string resolvedAction = string.IsNullOrWhiteSpace(action)
                ? (isOn ? "TURN_ON" : "TURN_OFF")
                : action.Trim();

            string resolvedStatus = !isOnline ? "OFFLINE" : (isOn ? "ON" : "OFF");
            string resolvedMessage = !string.IsNullOrWhiteSpace(message)
                ? message.Trim()
                : $"{(string.IsNullOrWhiteSpace(deviceName) ? $"Device #{deviceId}" : deviceName.Trim())} is now {resolvedStatus}.";

            var networkMessage = new NetworkMessage
            {
                Type = "DEVICE_UPDATE",
                RequestId = requestId,
                DeviceId = deviceId,
                RoomId = roomId,
                DeviceName = deviceName,
                IsOn = isOn,
                IsOnline = isOnline,
                Action = resolvedAction,
                Status = resolvedStatus,
                Message = resolvedMessage,
                Content = resolvedMessage,
                Timestamp = DateTime.Now.ToString("O")
            };

            RememberOutboundRequestId(requestId);

            return await SendViaSharedClientAsync(networkMessage, "Device Update", cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task<NetworkSendResult> SendViaSharedClientAsync(
            NetworkMessage message,
            string context,
            CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                await NetworkManager.Instance.SendAsync(message).ConfigureAwait(false);

                lock (_stateLock)
                {
                    _lastConnectionError = null;
                }

                return new NetworkSendResult(true, null, message.RequestId);
            }
            catch (OperationCanceledException)
            {
                string err = $"{context} send was cancelled.";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
            catch (InvalidOperationException ex)
            {
                string err = $"Connection unavailable while sending {context.ToLowerInvariant()}: {ex.Message}";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
            catch (IOException ex)
            {
                string err = $"Network connection lost while sending {context.ToLowerInvariant()}: {ex.Message}";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
            catch (SocketException ex)
            {
                string err = $"Socket error while sending {context.ToLowerInvariant()}: {ex.Message}";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
            catch (ObjectDisposedException)
            {
                string err = $"Connection closed while sending {context.ToLowerInvariant()}.";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
            catch (Exception ex)
            {
                string err = $"Unexpected network error while sending {context.ToLowerInvariant()}: {ex.Message}";
                ReportConnectionError(context, err);
                return new NetworkSendResult(false, err, message.RequestId);
            }
        }

        // ==========================================
        // INBOUND MESSAGE DISPATCHER & HANDLERS
        // ==========================================

        private void OnStructuredMessageReceived(NetworkMessage message)
        {
            if (message == null)
                return;

            // Offload so the TcpClientService receive loop is never blocked by DB or UI work.
            _ = Task.Run(() => ProcessIncomingMessageAsync(message));
        }

        /// <summary>
        /// Processes a parsed <see cref="NetworkMessage"/> through the appropriate handler.
        /// Exposed publicly so message handlers can also be exercised during integration tests.
        /// </summary>
        public async Task ProcessIncomingMessageAsync(NetworkMessage message)
        {
            if (message == null)
                return;

            string messageType = (message.Type ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(messageType))
                return;

            try
            {
                switch (messageType)
                {
                    case "SECURITY_ALERT":
                    case "SECURITY_EVENT":
                    case "ALERT":
                        await HandleSecurityAlertAsync(message).ConfigureAwait(false);
                        break;

                    case "BROADCAST":
                        await HandleBroadcastAsync(message).ConfigureAwait(false);
                        break;

                    case "DEVICE_UPDATE":
                    case "DEVICE_STATUS":
                        await HandleDeviceUpdateAsync(message).ConfigureAwait(false);
                        break;

                    case "ERROR":
                        HandleServerError(message);
                        break;

                    case "RESPONSE":
                        HandleServerResponse(message);
                        break;
                }
            }
            catch (Exception ex)
            {
                ReportConnectionError("Message Handler", $"Failed to process {messageType}: {ex.Message}");
            }
        }

        private async Task HandleSecurityAlertAsync(NetworkMessage message)
        {
            bool isOwnEcho = IsOwnOutboundRequest(message.RequestId);

            string eventType = message.EventType
                ?? message.GetExtraString("alertType", "event", "kind")
                ?? InferSecurityEventType(message.Action, message.Status, message.Message ?? message.Content)
                ?? "SecurityAlert";

            int? zoneId = message.ZoneId ?? message.GetExtraInt("zone_id");
            string? zoneName = message.ZoneName
                ?? message.RoomName
                ?? message.GetExtraString("zone", "location", "room", "room_name");

            int? deviceId = message.DeviceId ?? message.GetExtraInt("device_id");
            string severity = NormalizeSeverity(message.Severity, eventType, message.Action);

            string rawText = message.Message
                ?? message.Content
                ?? message.GetExtraString("description", "details", "alert", "text")
                ?? BuildSecurityFallbackMessage(eventType, zoneName, message.Status);

            string title = message.Title
                ?? message.GetExtraString("subject", "heading")
                ?? BuildSecurityTitle(eventType, zoneName);

            DateTime timestamp = message.ResolveTimestamp();
            int userId = UserSession.UserID;

            bool persistedEvent = false;
            bool persistedNotification = false;
            bool suppressedBySettings = false;

            await _incomingLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!isOwnEcho && userId > 0)
                {
                    try
                    {
                        persistedEvent = SqlSecurityRepository.RecordNetworkAlert(
                            userId,
                            eventType,
                            rawText,
                            severity,
                            zoneId,
                            zoneName,
                            deviceId,
                            message.Status);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SecurityNetworkingService] Failed to persist security alert: {ex.Message}");
                    }

                    persistedNotification = NotificationService.TryCreateNotification(
                        userId,
                        title,
                        rawText,
                        "Security",
                        out suppressedBySettings);
                }
            }
            finally
            {
                _incomingLock.Release();
            }

            var payload = new SecurityAlertPayload(
                Title: title,
                Message: rawText,
                Severity: severity,
                EventType: eventType,
                Action: message.Action,
                ZoneId: zoneId,
                ZoneName: zoneName,
                DeviceId: deviceId,
                Status: message.Status,
                Timestamp: timestamp,
                RequestId: message.RequestId,
                PersistedToDatabase: persistedEvent,
                PersistedToNotifications: persistedNotification);

            if (!isOwnEcho && !suppressedBySettings)
            {
                var notificationEntry = new NetworkNotificationEntry(
                    title,
                    rawText,
                    "Security",
                    timestamp,
                    persistedNotification,
                    "SECURITY_ALERT");

                RecordLiveNotification(notificationEntry);
                SafeInvoke(NetworkNotificationReceived, notificationEntry);
            }

            SafeInvoke(SecurityAlertReceived, payload);
        }

        private async Task HandleBroadcastAsync(NetworkMessage message)
        {
            string? text = message.Message
                ?? message.Content
                ?? message.GetExtraString("text", "body", "alert");

            if (string.IsNullOrWhiteSpace(text))
                return;

            text = text.Trim();

            string title = message.Title
                ?? message.GetExtraString("subject", "sender")
                ?? "Server Broadcast";

            string notificationType = NormalizeNotificationType(
                message.NotificationType ?? message.GetExtraString("category"),
                defaultType: "System");

            DateTime timestamp = message.ResolveTimestamp();
            int userId = UserSession.UserID;

            bool persistedNotification = false;
            bool suppressedBySettings = false;

            await _incomingLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (userId > 0)
                {
                    persistedNotification = NotificationService.TryCreateNotification(
                        userId,
                        title,
                        text,
                        notificationType,
                        out suppressedBySettings);
                }
            }
            finally
            {
                _incomingLock.Release();
            }

            var payload = new BroadcastMessagePayload(
                Title: title,
                Message: text,
                NotificationType: notificationType,
                Timestamp: timestamp,
                PersistedToNotifications: persistedNotification);

            if (!suppressedBySettings)
            {
                var notificationEntry = new NetworkNotificationEntry(
                    title,
                    text,
                    notificationType,
                    timestamp,
                    persistedNotification,
                    "BROADCAST");

                RecordLiveNotification(notificationEntry);
                SafeInvoke(NetworkNotificationReceived, notificationEntry);
            }
            SafeInvoke(BroadcastReceived, payload);
        }

        private async Task HandleDeviceUpdateAsync(NetworkMessage message)
        {
            bool isOwnEcho = IsOwnOutboundRequest(message.RequestId);

            int? deviceId = message.DeviceId ?? message.GetExtraInt("device_id", "id");
            int? roomId = message.RoomId ?? message.GetExtraInt("room_id");
            string? roomName = message.RoomName ?? message.GetExtraString("room", "room_name");
            string? deviceName = message.DeviceName ?? message.GetExtraString("name", "device", "device_name");

            bool? isOn = ResolveDevicePower(message);
            bool? isOnline = ResolveDeviceOnline(message);
            DateTime timestamp = message.ResolveTimestamp();

            bool persistedDb = false;
            bool persistedNotification = false;
            bool suppressedBySettings = false;
            bool stateChanged = true;
            int userId = UserSession.UserID;

            await _incomingLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!isOwnEcho && userId > 0 && deviceId.HasValue && (isOn.HasValue || isOnline.HasValue))
                {
                    try
                    {
                        RemoteDeviceUpdateResult? dbResult = RoomRepository.ApplyRemoteDeviceUpdate(
                            userId,
                            deviceId.Value,
                            isOn,
                            isOnline);

                        if (dbResult != null)
                        {
                            persistedDb = true;
                            stateChanged = dbResult.Changed;
                            roomId ??= dbResult.RoomId;
                            if (string.IsNullOrWhiteSpace(roomName))
                                roomName = dbResult.RoomName;
                            if (string.IsNullOrWhiteSpace(deviceName))
                                deviceName = dbResult.DeviceName;
                            isOn ??= dbResult.IsOn;
                            isOnline ??= dbResult.IsOnline;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SecurityNetworkingService] Failed to apply remote device update: {ex.Message}");
                    }
                }

                if (!isOwnEcho && userId > 0 && stateChanged)
                {
                    string notifTitle = BuildDeviceUpdateTitle(deviceName, isOn, isOnline);
                    string notifMessage = BuildDeviceUpdateMessage(message, deviceId, deviceName, roomName, isOn, isOnline);

                    persistedNotification = NotificationService.TryCreateNotification(
                        userId,
                        notifTitle,
                        notifMessage,
                        "Device",
                        out suppressedBySettings);
                }
            }
            finally
            {
                _incomingLock.Release();
            }

            string finalMessage = BuildDeviceUpdateMessage(message, deviceId, deviceName, roomName, isOn, isOnline);

            var payload = new DeviceUpdatePayload(
                DeviceId: deviceId,
                RoomId: roomId,
                RoomName: roomName,
                DeviceName: deviceName,
                IsOn: isOn,
                IsOnline: isOnline,
                Action: message.Action,
                Status: message.Status,
                Message: finalMessage,
                Timestamp: timestamp,
                RequestId: message.RequestId,
                PersistedToDatabase: persistedDb,
                PersistedToNotifications: persistedNotification);

            if (!isOwnEcho && stateChanged && !suppressedBySettings)
            {
                string notifTitle = BuildDeviceUpdateTitle(deviceName, isOn, isOnline);
                var notificationEntry = new NetworkNotificationEntry(
                    notifTitle,
                    finalMessage,
                    "Device",
                    timestamp,
                    persistedNotification,
                    "DEVICE_UPDATE");

                RecordLiveNotification(notificationEntry);
                SafeInvoke(NetworkNotificationReceived, notificationEntry);
            }

            SafeInvoke(DeviceUpdateReceived, payload);
        }

        private void HandleServerError(NetworkMessage message)
        {
            string errorText = message.Message
                ?? message.Content
                ?? "The server reported an error.";

            ReportConnectionError("Server Error", errorText);
        }

        private void HandleServerResponse(NetworkMessage message)
        {
            if (message.Success == false)
            {
                string responseError = message.Message
                    ?? message.Content
                    ?? "The server could not process the request.";

                ReportConnectionError("Server Response", responseError);
            }
        }

        // ==========================================
        // CONNECTION STATUS & LOG MONITORING
        // ==========================================

        private void OnConnectionStatusChanged(bool isConnected, string statusText)
        {
            string normalizedStatus = string.IsNullOrWhiteSpace(statusText)
                ? (isConnected ? "Connected" : "Disconnected")
                : statusText.Trim();

            lock (_stateLock)
            {
                _connectionStatus = normalizedStatus;
                if (isConnected)
                    _lastConnectionError = null;
            }

            SafeInvoke(ConnectionStatusChanged, isConnected, normalizedStatus);
        }

        private void OnClientLogAdded(string logLine)
        {
            if (string.IsNullOrWhiteSpace(logLine))
                return;

            if (logLine.StartsWith("[Connection Failed]", StringComparison.OrdinalIgnoreCase) ||
                logLine.StartsWith("[Network Error]", StringComparison.OrdinalIgnoreCase) ||
                logLine.StartsWith("[Receive Error]", StringComparison.OrdinalIgnoreCase) ||
                logLine.StartsWith("[Server Error]", StringComparison.OrdinalIgnoreCase) ||
                logLine.StartsWith("[Error]", StringComparison.OrdinalIgnoreCase))
            {
                ReportConnectionError("TCP Client", logLine);
            }
        }

        // ==========================================
        // PARSING & HELPERS
        // ==========================================

        private void RememberOutboundRequestId(string requestId)
        {
            if (string.IsNullOrWhiteSpace(requestId))
                return;

            lock (_stateLock)
            {
                if (_outboundRequestIds.Add(requestId))
                {
                    _outboundRequestQueue.Enqueue(requestId);
                    while (_outboundRequestQueue.Count > MaxOutboundRequestHistory)
                    {
                        string oldest = _outboundRequestQueue.Dequeue();
                        _outboundRequestIds.Remove(oldest);
                    }
                }
            }
        }

        private bool IsOwnOutboundRequest(string? requestId)
        {
            if (string.IsNullOrWhiteSpace(requestId))
                return false;

            lock (_stateLock)
            {
                return _outboundRequestIds.Contains(requestId.Trim());
            }
        }

        private void RecordLiveNotification(NetworkNotificationEntry entry)
        {
            lock (_stateLock)
            {
                _recentNotifications.Insert(0, entry);
                if (_recentNotifications.Count > MaxLiveNotifications)
                    _recentNotifications.RemoveRange(MaxLiveNotifications, _recentNotifications.Count - MaxLiveNotifications);
            }
        }

        private static bool? ResolveDevicePower(NetworkMessage message)
        {
            if (message.IsOn.HasValue)
                return message.IsOn.Value;

            bool? extraPower = message.GetExtraBool("power", "is_on", "poweredOn", "state");
            if (extraPower.HasValue)
                return extraPower.Value;

            string? status = message.Status?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(status))
            {
                switch (status)
                {
                    case "ON":
                    case "POWER_ON":
                    case "ACTIVE":
                    case "ENABLED":
                    case "OPEN":
                    case "TRUE":
                    case "1":
                        return true;

                    case "OFF":
                    case "POWER_OFF":
                    case "INACTIVE":
                    case "DISABLED":
                    case "CLOSED":
                    case "FALSE":
                    case "0":
                        return false;
                }
            }

            string? action = message.Action?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(action))
            {
                switch (action)
                {
                    case "TURN_ON":
                    case "POWER_ON":
                    case "ON":
                    case "START":
                    case "ENABLE":
                    case "OPEN":
                        return true;

                    case "TURN_OFF":
                    case "POWER_OFF":
                    case "OFF":
                    case "STOP":
                    case "DISABLE":
                    case "CLOSE":
                        return false;
                }
            }

            return null;
        }

        private static bool? ResolveDeviceOnline(NetworkMessage message)
        {
            if (message.IsOnline.HasValue)
                return message.IsOnline.Value;

            bool? extraOnline = message.GetExtraBool("online", "is_online", "connected", "available");
            if (extraOnline.HasValue)
                return extraOnline.Value;

            string? status = message.Status?.Trim().ToUpperInvariant();
            if (status is "ONLINE" or "CONNECTED")
                return true;
            if (status is "OFFLINE" or "DISCONNECTED")
                return false;

            string? action = message.Action?.Trim().ToUpperInvariant();
            if (action is "ONLINE" or "CONNECT")
                return true;
            if (action is "OFFLINE" or "DISCONNECT")
                return false;

            return null;
        }

        private static string NormalizeSeverity(string? severity, string? eventType, string? action)
        {
            if (!string.IsNullOrWhiteSpace(severity))
            {
                switch (severity.Trim().ToLowerInvariant())
                {
                    case "critical":
                    case "high":
                    case "danger":
                    case "emergency":
                    case "alarm":
                    case "triggered":
                        return "Critical";

                    case "warning":
                    case "warn":
                    case "medium":
                    case "alert":
                        return "Warning";

                    case "info":
                    case "low":
                    case "normal":
                    case "ok":
                        return "Info";
                }
            }

            string combined = $"{eventType} {action}".ToLowerInvariant();
            if (combined.Contains("alarmtriggered") ||
                combined.Contains("triggered") ||
                combined.Contains("intrusion") ||
                combined.Contains("breach") ||
                combined.Contains("fire") ||
                combined.Contains("smoke"))
            {
                return "Critical";
            }

            if (combined.Contains("motion") ||
                combined.Contains("door_open") ||
                combined.Contains("opened") ||
                combined.Contains("alert"))
            {
                return "Warning";
            }

            if (combined.Contains("armed") ||
                combined.Contains("disarm") ||
                combined.Contains("reset") ||
                combined.Contains("closed"))
            {
                return "Info";
            }

            return "Warning";
        }

        private static string? InferSecurityEventType(string? action, string? status, string? text)
        {
            string combined = $"{action} {status} {text}".ToLowerInvariant();
            if (combined.Contains("triggered") || combined.Contains("intrusion") || combined.Contains("breach"))
                return "AlarmTriggered";
            if (combined.Contains("disarm"))
                return "AlarmDisarmed";
            if (combined.Contains("arm"))
                return "AlarmArmed";
            if (combined.Contains("motion"))
                return "Motion";
            if (combined.Contains("door"))
                return "Door";
            if (combined.Contains("reset"))
                return "Reset";
            if (combined.Contains("camera"))
                return "Camera";
            return null;
        }

        private static string BuildSecurityTitle(string eventType, string? zoneName)
        {
            string label = eventType.Trim().ToLowerInvariant() switch
            {
                "alarmtriggered" => "Security Alarm Triggered",
                "alarmarmed" => "Security System Armed",
                "alarmdisarmed" => "Security System Disarmed",
                "motion" => "Motion Detected",
                "door" => "Door Security Alert",
                "reset" => "Security Zone Reset",
                "camera" => "Camera Security Update",
                _ => "Security Alert"
            };

            return string.IsNullOrWhiteSpace(zoneName) ? label : $"{label} — {zoneName.Trim()}";
        }

        private static string BuildSecurityFallbackMessage(string eventType, string? zoneName, string? status)
        {
            string zonePart = string.IsNullOrWhiteSpace(zoneName) ? string.Empty : $" in {zoneName.Trim()}";
            string statusPart = string.IsNullOrWhiteSpace(status) ? string.Empty : $" ({status.Trim()})";
            return $"Security event '{eventType}' received{zonePart}{statusPart}.";
        }

        private static string NormalizeNotificationType(string? candidate, string defaultType)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return defaultType;

            return candidate.Trim().ToLowerInvariant() switch
            {
                "security" => "Security",
                "device" => "Device",
                "lighting" => "Lighting",
                "automation" => "Automation",
                "energy" => "Energy",
                "system" => "System",
                _ => defaultType
            };
        }

        private static string BuildDeviceUpdateTitle(string? deviceName, bool? isOn, bool? isOnline)
        {
            if (isOnline == false)
                return "Device Offline";
            if (isOn == true)
                return "Device Turned On";
            if (isOn == false)
                return "Device Turned Off";
            return string.IsNullOrWhiteSpace(deviceName) ? "Device Updated" : $"{deviceName.Trim()} Updated";
        }

        private static string BuildDeviceUpdateMessage(
            NetworkMessage message,
            int? deviceId,
            string? deviceName,
            string? roomName,
            bool? isOn,
            bool? isOnline)
        {
            if (!string.IsNullOrWhiteSpace(message.Message))
                return message.Message.Trim();

            if (!string.IsNullOrWhiteSpace(message.Content))
                return message.Content.Trim();

            string name = !string.IsNullOrWhiteSpace(deviceName)
                ? deviceName.Trim()
                : deviceId.HasValue ? $"Device #{deviceId.Value}" : "A smart device";

            string roomPart = string.IsNullOrWhiteSpace(roomName) ? string.Empty : $" in {roomName.Trim()}";

            if (isOnline == false)
                return $"{name}{roomPart} went OFFLINE.";

            if (isOn.HasValue)
                return $"{name}{roomPart} was turned {(isOn.Value ? "ON" : "OFF")}.";

            if (!string.IsNullOrWhiteSpace(message.Status))
                return $"{name}{roomPart} status changed to {message.Status.Trim()}.";

            return $"{name}{roomPart} state was updated remotely.";
        }

        private static void SafeInvoke<T>(Action<T>? handler, T arg)
        {
            if (handler == null)
                return;

            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((Action<T>)subscriber)(arg);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SecurityNetworkingService] Event subscriber error: {ex.Message}");
                }
            }
        }

        private static void SafeInvoke<T1, T2>(Action<T1, T2>? handler, T1 arg1, T2 arg2)
        {
            if (handler == null)
                return;

            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((Action<T1, T2>)subscriber)(arg1, arg2);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SecurityNetworkingService] Event subscriber error: {ex.Message}");
                }
            }
        }
    }
}
