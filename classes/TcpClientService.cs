using System.Collections.Concurrent;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WinFormsApp2.classes
{
    public class TcpClientService
    {
        private static readonly Lazy<TcpClientService> _instance = new(() => new TcpClientService());
        public static TcpClientService Instance => _instance.Value;

        private TcpClient? _client;
        private NetworkStream? _stream;
        private CancellationTokenSource? _cts;
        private Task? _receiveLoopTask;

        private readonly HashSet<CancellationTokenSource> _pendingConnectCts = new();
        private readonly SemaphoreSlim _connectionLock = new(1, 1);
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly object _pendingCtsSync = new();

        private sealed record PendingRequest(
            NetworkStream Stream, string Id, TaskCompletionSource<NetworkMessage> Response);

        private PendingRequest? _pendingAuthentication;
        private NetworkStream? _authenticatedStream;

        public bool IsConnected => _client?.Connected == true;
        public bool IsAuthenticated => IsConnected && _stream is { } stream &&
            ReferenceEquals(stream, Volatile.Read(ref _authenticatedStream));
        public string ConnectionStatus => IsAuthenticated ? "Authenticated" :
            IsConnected ? "Connected — authentication required" : "Disconnected";

        public static bool IsLoopbackAddress(string address) =>
            IPAddress.TryParse(address.Trim(), out var ip) && IPAddress.IsLoopback(ip);
        public string CurrentServerIP { get; private set; } = "127.0.0.1";
        public int CurrentPort { get; private set; } = 5000;

        public event Action<bool, string>? ConnectionStatusChanged;
        public event Action<NetworkMessage>? StructuredMessageReceived;
        public event Action<string>? MessageReceived;
        public event Action<string>? LogAdded;

        internal TcpClientService() { }

        public Task ConnectAsync(string ipAddress, int port)
            => ConnectAsync(ipAddress, port, CancellationToken.None);

        public async Task ConnectAsync(string ipAddress, int port, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(ipAddress) || !IPAddress.TryParse(ipAddress.Trim(), out _))
                throw new ArgumentException("Please enter a valid IPv4 address (e.g., 127.0.0.1).");

            if (port < 1 || port > 65535)
                throw new ArgumentException("Port number must be between 1 and 65535.");

            using CancellationTokenSource attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            RegisterPendingConnectCts(attemptCts);

            bool lockAcquired = false;
            TcpClient? ownedClient = null;
            NetworkStream? ownedStream = null;
            CancellationTokenSource? ownedReceiveCts = null;

            try
            {
                await _connectionLock.WaitAsync(attemptCts.Token);
                lockAcquired = true;

                // فحص الإلغاء فور الحصول على القفل وقبل لمس أي موارد
                attemptCts.Token.ThrowIfCancellationRequested();

                if (IsConnected)
                {
                    LogAdded?.Invoke("[Warning] Already connected to the server.");
                    return;
                }

                await CleanupConnectionInternalAsync();

                ownedClient = new TcpClient();
                ownedReceiveCts = new CancellationTokenSource();

                string targetIp = ipAddress.Trim();
                CurrentServerIP = targetIp;
                CurrentPort = port;

                LogAdded?.Invoke($"[Connecting] Connecting to {targetIp}:{port}...");
                await ownedClient.ConnectAsync(targetIp, port, attemptCts.Token);

                attemptCts.Token.ThrowIfCancellationRequested();

                ownedStream = ownedClient.GetStream();

                // نقل ملكية الاتصال للحقول المشتركة فقط بعد نجاح الاتصال بالكامل تحت حماية القفل
                _client = ownedClient;
                _stream = ownedStream;
                _cts = ownedReceiveCts;

                ConnectionStatusChanged?.Invoke(true, ConnectionStatus);
                LogAdded?.Invoke($"[Connected] Connected to {targetIp}:{port}");

                TcpClient loopClient = ownedClient;
                NetworkStream loopStream = ownedStream;
                CancellationToken loopToken = ownedReceiveCts.Token;

                // تم نقل الملكية بنجاح فلا يتم التخلص منها في بلوك الفشل المحلي
                ownedClient = null;
                ownedStream = null;
                ownedReceiveCts = null;

                _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(loopClient, loopStream, loopToken));
            }
            catch (OperationCanceledException)
            {
                // تنظيف الموارد المحلية الخاصة بهذه المحاولة فقط بدون لمس أي اتصال آخر
                DisposeLocalAttemptResources(ownedClient, ownedStream, ownedReceiveCts);

                if (lockAcquired)
                {
                    await CleanupConnectionInternalAsync();
                    ConnectionStatusChanged?.Invoke(false, "Disconnected");
                }

                LogAdded?.Invoke("[Cancelled] Connection attempt was cancelled.");
                throw;
            }
            catch (SocketException ex)
            {
                DisposeLocalAttemptResources(ownedClient, ownedStream, ownedReceiveCts);

                if (lockAcquired)
                {
                    await CleanupConnectionInternalAsync();
                    ConnectionStatusChanged?.Invoke(false, "Disconnected");
                }

                LogAdded?.Invoke($"[Connection Failed] Server unreachable: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                DisposeLocalAttemptResources(ownedClient, ownedStream, ownedReceiveCts);

                if (lockAcquired)
                {
                    await CleanupConnectionInternalAsync();
                    ConnectionStatusChanged?.Invoke(false, "Disconnected");
                }

                LogAdded?.Invoke($"[Error] {ex.Message}");
                throw;
            }
            finally
            {
                UnregisterPendingConnectCts(attemptCts);

                if (lockAcquired)
                    _connectionLock.Release();
            }
        }

        public async Task AuthenticateAsync(string email, string password, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NetworkStream stream = _stream ?? throw new InvalidOperationException("Connect before authenticating.");
            if (stream.Socket.RemoteEndPoint is not IPEndPoint peer || !IPAddress.IsLoopback(peer.Address))
                throw new InvalidOperationException("Password authentication requires a loopback connection.");

            if (IsAuthenticated)
                throw new InvalidOperationException("Disconnect before authenticating again.");

            var request = new PendingRequest(stream, Guid.NewGuid().ToString("N"),
                new TaskCompletionSource<NetworkMessage>(TaskCreationOptions.RunContinuationsAsynchronously));
            if (Interlocked.CompareExchange(ref _pendingAuthentication, request, null) != null)
                throw new InvalidOperationException("Authentication is already in progress.");

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                string frame = JsonSerializer.Serialize(new { type = "AUTH", requestId = request.Id, email, password }) + "\n";
                Task send = WriteAsync(stream, frame, requiresAuthentication: false, sensitive: true, deadline.Token);
                frame = string.Empty;
                password = string.Empty;
                await send.ConfigureAwait(false);

                NetworkMessage response = await request.Response.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
                if (response.Success != true)
                    throw new InvalidOperationException("The server rejected authentication. Check your credentials and try again.");

                await _connectionLock.WaitAsync(deadline.Token).ConfigureAwait(false);
                try
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(stream, _stream) || !IsConnected)
                        throw new IOException("The connection closed during authentication.");
                    Volatile.Write(ref _authenticatedStream, stream);
                    ConnectionStatusChanged?.Invoke(true, "Authenticated");
                    LogAdded?.Invoke("[Authenticated] Server authentication succeeded.");
                }
                finally
                {
                    _connectionLock.Release();
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await CloseUnconfirmedAuthenticationAsync(stream).ConfigureAwait(false);
                throw new TimeoutException("The server did not confirm authentication in time.");
            }
            catch (OperationCanceledException)
            {
                await CloseUnconfirmedAuthenticationAsync(stream).ConfigureAwait(false);
                throw;
            }
            finally
            {
                Interlocked.CompareExchange(ref _pendingAuthentication, null, request);
            }
        }

        private async Task CloseUnconfirmedAuthenticationAsync(NetworkStream stream)
        {
            await _connectionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (ReferenceEquals(stream, _stream))
                {
                    await CleanupConnectionInternalAsync().ConfigureAwait(false);
                    ConnectionStatusChanged?.Invoke(false, "Disconnected");
                }
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        private readonly ConcurrentDictionary<string, PendingRequest> _pendingReplies = new();

        public async Task<NetworkMessage> RequestAsync(NetworkMessage message, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDomainMessage(message.Type.Trim().ToUpperInvariant()) || string.IsNullOrWhiteSpace(message.RequestId))
                throw new ArgumentException("A domain message with a request ID is required.", nameof(message));

            NetworkStream stream = _stream ?? throw new InvalidOperationException("Connect before sending Smart Home requests.");
            if (!ReferenceEquals(stream, Volatile.Read(ref _authenticatedStream)))
                throw new InvalidOperationException("Authenticate before sending Smart Home requests.");

            var pending = new PendingRequest(stream, message.RequestId,
                new TaskCompletionSource<NetworkMessage>(TaskCreationOptions.RunContinuationsAsynchronously));
            if (!_pendingReplies.TryAdd(pending.Id, pending))
                throw new InvalidOperationException("A request with this ID is already pending.");

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await WriteAsync(stream, message.ToJsonLine(), requiresAuthentication: true,
                    sensitive: false, deadline.Token).ConfigureAwait(false);
                return await pending.Response.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The server did not confirm this command. Refresh before trying again.");
            }
            finally
            {
                _pendingReplies.TryRemove(pending.Id, out _);
            }
        }

        public Task SendAsync(NetworkMessage message) =>
            message == null ? Task.CompletedTask : SendRawLineAsync(message.ToJsonLine());

        public Task SendRawLineAsync(string data)
        {
            if (string.IsNullOrWhiteSpace(data))
                return Task.CompletedTask;

            NetworkStream stream = _stream ?? throw new InvalidOperationException("Cannot send data: Client is not connected to the server.");
            bool requiresAuthentication = false;
            foreach (string line in data.Split('\n'))
            {
                if (!line.TrimStart().StartsWith('{'))
                    continue;

                try
                {
                    using var document = JsonDocument.Parse(line);
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        continue;

                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (!property.Name.Equals("type", StringComparison.OrdinalIgnoreCase) ||
                            property.Value.ValueKind != JsonValueKind.String)
                            continue;

                        string? type = property.Value.GetString()?.Trim().ToUpperInvariant();
                        if (type == "AUTH")
                            throw new InvalidOperationException("Use AuthenticateAsync for AUTH requests.");
                        requiresAuthentication |= IsDomainMessage(type);
                    }
                }
                catch (JsonException)
                {
                    // Raw diagnostic frames can be malformed and are validated by the server.
                }
            }

            return WriteAsync(stream, data.EndsWith("\n") ? data : data + "\n",
                requiresAuthentication, sensitive: false, CancellationToken.None);
        }

        private static bool IsDomainMessage(string? type) =>
            type is "DEVICE_CONTROL" or "DEVICE_UPDATE" or "DEVICE_STATUS" or
                "SECURITY_ALERT" or "SECURITY_EVENT" or "ALERT" or "LIGHTING_CONTROL" or "LIGHTING_UPDATE" or "NOTIFICATIONS_CHANGED" or "ENERGY_SETTINGS_CHANGED";

        private async Task WriteAsync(NetworkStream stream, string frame, bool requiresAuthentication,
            bool sensitive, CancellationToken cancellationToken)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(frame);
            string log = sensitive ? "[Sent] AUTH request" : $"[Sent] {frame.Trim()}";
            frame = string.Empty;

            try
            {
                await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (!ReferenceEquals(_stream, stream) || !IsConnected)
                        throw new IOException("The connection closed before the message could be sent.");
                    if (requiresAuthentication && !ReferenceEquals(stream, Volatile.Read(ref _authenticatedStream)))
                        throw new InvalidOperationException("Authenticate before sending Smart Home requests.");

                    await stream.WriteAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    LogAdded?.Invoke(log);
                }
                catch (OperationCanceledException)
                {
                    // A cancelled write can leave a partial frame on the wire.
                    stream.Socket.Dispose();
                    throw;
                }
                catch (IOException)
                {
                    // Interrupt the owning receive loop without closing a replacement connection.
                    stream.Socket.Dispose();
                    LogAdded?.Invoke("[Network Error] Lost connection while sending.");
                    throw;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            finally
            {
                if (sensitive)
                    Array.Clear(buffer);
            }
        }

        private async Task ReceiveLoopAsync(TcpClient ownedClient, NetworkStream ownedStream, CancellationToken token)
        {
            byte[] buffer = new byte[4096];
            char[] charBuffer = new char[4096];
            Decoder utf8Decoder = Encoding.UTF8.GetDecoder();
            StringBuilder messageBuffer = new();

            try
            {
                while (!token.IsCancellationRequested && ownedClient.Connected)
                {
                    int bytesRead = await ownedStream.ReadAsync(buffer, 0, buffer.Length, token);

                    if (bytesRead == 0)
                    {
                        int trailingChars = utf8Decoder.GetChars(Array.Empty<byte>(), 0, 0, charBuffer, 0, flush: true);
                        if (trailingChars > 0)
                            messageBuffer.Append(charBuffer, 0, trailingChars);

                        LogAdded?.Invoke("[Disconnected] Server closed the connection.");
                        break;
                    }

                    int charsDecoded = utf8Decoder.GetChars(buffer, 0, bytesRead, charBuffer, 0, flush: false);
                    if (charsDecoded > 0)
                    {
                        messageBuffer.Append(charBuffer, 0, charsDecoded);
                    }

                    string accumulated = messageBuffer.ToString();
                    int newlineIndex;
                    while ((newlineIndex = accumulated.IndexOf('\n')) != -1)
                    {
                        string completeLine = accumulated.Substring(0, newlineIndex).Trim();
                        accumulated = accumulated.Substring(newlineIndex + 1);

                        if (!string.IsNullOrEmpty(completeLine))
                        {
                            await HandleIncomingLineAsync(ownedStream, completeLine).ConfigureAwait(false);
                        }
                    }

                    messageBuffer.Clear();
                    messageBuffer.Append(accumulated);
                }
            }
            catch (OperationCanceledException)
            {
                // إيقاف طبيعي عند الضغط على Disconnect أو إغلاق التطبيق
            }
            catch (ObjectDisposedException)
            {
                // تم إغلاق الـ Stream أثناء التنظيف
            }
            catch (IOException ex)
            {
                if (!token.IsCancellationRequested)
                    LogAdded?.Invoke($"[Network Error] Server disconnected unexpectedly: {ex.Message}");
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    LogAdded?.Invoke($"[Receive Error] {ex.Message}");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    await _connectionLock.WaitAsync();
                    try
                    {
                        // تنظيف الحالة المشتركة فقط إذا كان هذا اللوب ما زال يملك الاتصال النشط الحالي
                        if (!token.IsCancellationRequested && ReferenceEquals(_client, ownedClient))
                        {
                            CleanupSocketsOnly();
                            DisposeReceiveCts();
                            _receiveLoopTask = null;
                            ConnectionStatusChanged?.Invoke(false, "Disconnected");
                        }
                    }
                    finally
                    {
                        _connectionLock.Release();
                    }
                }
            }
        }

        private async Task HandleIncomingLineAsync(NetworkStream stream, string rawLine)
        {
            var parsed = NetworkMessage.FromJson(rawLine);
            string msgType = parsed?.Type?.Trim().ToUpperInvariant() ?? "RAW";

            var authentication = Volatile.Read(ref _pendingAuthentication);
            if (authentication != null && ReferenceEquals(authentication.Stream, stream) &&
                parsed?.RequestId == authentication.Id)
            {
                if (msgType == "RESPONSE" && parsed.Success.HasValue)
                    authentication.Response.TrySetResult(parsed);
                return;
            }

            if (msgType == "RESPONSE" && parsed?.Success is not null && parsed.RequestId is { } id &&
                _pendingReplies.TryGetValue(id, out var pending) && ReferenceEquals(pending.Stream, stream))
            {
                pending.Response.TrySetResult(parsed);
                return;
            }

            if (msgType == "AUTH" || (IsDomainMessage(msgType) &&
                !ReferenceEquals(stream, Volatile.Read(ref _authenticatedStream))))
                return;

            switch (msgType)
            {
                case "WELCOME":
                    LogAdded?.Invoke($"[Server Welcome] {parsed?.Message ?? parsed?.Content ?? rawLine}");
                    break;

                case "PING":
                    LogAdded?.Invoke("[Received] PING from server -> Sending PONG...");
                    await WriteAsync(stream, new NetworkMessage { Type = "PONG" }.ToJsonLine(),
                        requiresAuthentication: false, sensitive: false, CancellationToken.None).ConfigureAwait(false);
                    break;

                case "BROADCAST":
                    LogAdded?.Invoke($"[Broadcast] {parsed?.Message ?? parsed?.Content ?? rawLine}");
                    break;

                case "ERROR":
                    LogAdded?.Invoke($"[Server Error] {parsed?.Message ?? parsed?.Content ?? rawLine}");
                    break;

                default:
                    LogAdded?.Invoke($"[Received - {msgType}] {rawLine}");
                    break;
            }

            MessageReceived?.Invoke(rawLine);
            if (parsed != null)
                StructuredMessageReceived?.Invoke(parsed);
        }

        public async Task DisconnectAsync(string reason = "Disconnected by user")
        {
            CancelAllPendingConnectAttempts();

            await _connectionLock.WaitAsync();
            try
            {
                await CleanupConnectionInternalAsync();
                ConnectionStatusChanged?.Invoke(false, "Disconnected");
                LogAdded?.Invoke($"[Disconnected] {reason}.");
            }
            catch (Exception ex)
            {
                LogAdded?.Invoke($"[Cleanup Error] {ex.Message}");
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async Task ReconnectAsync()
        {
            LogAdded?.Invoke($"[Reconnecting] Attempting to reconnect to {CurrentServerIP}:{CurrentPort}...");
            await DisconnectAsync("Reconnecting");
            await Task.Delay(500);
            await ConnectAsync(CurrentServerIP, CurrentPort);
        }

        private void RegisterPendingConnectCts(CancellationTokenSource cts)
        {
            lock (_pendingCtsSync)
            {
                _pendingConnectCts.Add(cts);
            }
        }

        private void UnregisterPendingConnectCts(CancellationTokenSource cts)
        {
            lock (_pendingCtsSync)
            {
                _pendingConnectCts.Remove(cts);
            }
        }

        private void CancelAllPendingConnectAttempts()
        {
            CancellationTokenSource[] pending;
            lock (_pendingCtsSync)
            {
                pending = new CancellationTokenSource[_pendingConnectCts.Count];
                _pendingConnectCts.CopyTo(pending);
            }

            foreach (var cts in pending)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private static void DisposeLocalAttemptResources(
            TcpClient? client,
            NetworkStream? stream,
            CancellationTokenSource? cts)
        {
            try { stream?.Close(); } catch { }
            try { stream?.Dispose(); } catch { }
            try { client?.Close(); } catch { }
            try { client?.Dispose(); } catch { }
            try { cts?.Dispose(); } catch { }
        }

        private async Task CleanupConnectionInternalAsync()
        {
            try { _cts?.Cancel(); } catch { }

            CleanupSocketsOnly();

            Task? loopTask = _receiveLoopTask;
            _receiveLoopTask = null;

            if (loopTask != null && Task.CurrentId != loopTask.Id)
            {
                try
                {
                    await loopTask.WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch { }
            }

            DisposeReceiveCts();
        }

        private void CleanupSocketsOnly()
        {
            Volatile.Write(ref _authenticatedStream, null);
            var authentication = Interlocked.Exchange(ref _pendingAuthentication, null);
            authentication?.Response.TrySetException(new IOException("The connection closed during authentication."));
            foreach (var reply in _pendingReplies.Values)
            {
                if (ReferenceEquals(reply.Stream, _stream))
                    reply.Response.TrySetException(new IOException("The connection closed before the command was confirmed."));
            }

            try { _stream?.Close(); } catch { }
            try { _stream?.Dispose(); } catch { }
            try { _client?.Close(); } catch { }
            try { _client?.Dispose(); } catch { }

            _stream = null;
            _client = null;
        }

        private void DisposeReceiveCts()
        {
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }
}