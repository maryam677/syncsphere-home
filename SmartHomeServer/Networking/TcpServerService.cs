
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SmartHomeServer.Networking
{
    public partial class TcpServerService
    {
        private TcpListener? listener;
        private CancellationTokenSource? cts;
        private Task? acceptTask;

        private readonly object clientsLock = new();

        private readonly Dictionary<int, ClientConnection> clients = new();

        private readonly List<Task> clientTasks = new();

        private int nextClientId = 0;

        public bool IsRunning { get; private set; }

        public event Action<string>? LogReceived;
        public event Action<string[]>? ClientsChanged;

        private class ClientConnection
        {
            public int Id { get; init; }

            public required TcpClient Client { get; init; }

            public required string Address { get; init; }

            public SemaphoreSlim SendLock { get; } = new(1, 1);
            public int UserId;
            public int FailedAuthenticationAttempts;
        }

        // =========================
        // Start Server
        // =========================

        public Task StartAsync(int port)
        {
            if (IsRunning)
                throw new InvalidOperationException(
                    "Server is already running.");

            if (port < 1 || port > 65535)
                throw new ArgumentException("Invalid port number.");

            cts = new CancellationTokenSource();

            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);

                listener.Start();

                IsRunning = true;

                Log($"Server started on 127.0.0.1 port {port}");

                acceptTask = AcceptClientsAsync(cts.Token);

                return Task.CompletedTask;
            }
            catch
            {
                listener?.Stop();
                listener = null;

                cts.Dispose();
                cts = null;

                IsRunning = false;

                throw;
            }
        }

        // =========================
        // Accept Multiple Clients
        // =========================

        private async Task AcceptClientsAsync(
            CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    TcpClient client =
                        await listener!.AcceptTcpClientAsync(token)
                            .ConfigureAwait(false);

                    if (token.IsCancellationRequested)
                    {
                        client.Dispose();
                        break;
                    }

                    int id = Interlocked.Increment(
                        ref nextClientId);

                    var connection = new ClientConnection
                    {
                        Id = id,
                        Client = client,
                        Address = client.Client.RemoteEndPoint?
                            .ToString() ?? "Unknown"
                    };

                    lock (clientsLock)
                    {
                        clients.Add(id, connection);
                    }

                    Log($"Client {id} connected: {connection.Address}");

                    NotifyClientsChanged();

                    Task task = HandleClientAsync(
                        connection, token);

                    lock (clientsLock)
                    {
                        clientTasks.RemoveAll(t => t.IsCompleted);
                        clientTasks.Add(task);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal server shutdown.
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    Log($"Accept error: {ex.Message}");
            }
        }

        // =========================
        // Receive Client Messages
        // =========================

        private async Task HandleClientAsync(
            ClientConnection connection,
            CancellationToken token)
        {
            try
            {
                NetworkStream stream =
                    connection.Client.GetStream();

                byte[] buffer = new byte[4096];

                List<byte> messageBuffer = new();

                await SendAsync(
                    connection,
                    JsonSerializer.Serialize(new
                    {
                        type = "WELCOME",
                        clientId = connection.Id,
                        message = "Connected to Smart Home Server"
                    }),
                    token).ConfigureAwait(false);

                while (!token.IsCancellationRequested)
                {
                    int bytesRead = await stream.ReadAsync(
                        buffer.AsMemory(),
                        token).ConfigureAwait(false);

                    if (bytesRead == 0)
                        break;

                    for (int i = 0; i < bytesRead; i++)
                    {
                        if (buffer[i] == (byte)'\n')
                        {
                            string message = Encoding.UTF8
                                .GetString(messageBuffer.ToArray())
                                .Trim();

                            messageBuffer.Clear();

                            if (!string.IsNullOrWhiteSpace(message))
                            {
                                await ProcessMessageAsync(
                                    connection,
                                    message,
                                    token).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            messageBuffer.Add(buffer[i]);

                            if (messageBuffer.Count > 65536)
                                throw new IOException(
                                    "Message size limit exceeded.");
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal cancellation.
            }
            catch (IOException ex)
            {
                if (!token.IsCancellationRequested)
                    Log($"Client {connection.Id}: {ex.Message}");
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    Log($"Client {connection.Id} error: {ex.Message}");
            }
            finally
            {
                lock (clientsLock)
                {
                    clients.Remove(connection.Id);
                }

                connection.Client.Dispose();

                Log($"Client {connection.Id} disconnected");

                NotifyClientsChanged();
            }
        }

        // =========================
        // Send Message
        // =========================

        private async Task SendAsync(
            ClientConnection connection,
            string message,
            CancellationToken token)
        {
            byte[] data =
                Encoding.UTF8.GetBytes(message + "\n");

            await connection.SendLock.WaitAsync(token)
                .ConfigureAwait(false);

            try
            {
                NetworkStream stream =
                    connection.Client.GetStream();

                await stream.WriteAsync(
                    data.AsMemory(),
                    token).ConfigureAwait(false);
            }
            finally
            {
                connection.SendLock.Release();
            }
        }

        // =========================
        // Broadcast to All Clients
        // =========================

        public async Task BroadcastAsync(string message)
        {
            if (!IsRunning || cts == null)
                throw new InvalidOperationException(
                    "Server is not running.");

            if (string.IsNullOrWhiteSpace(message))
                throw new ArgumentException(
                    "Message cannot be empty.");

            CancellationToken token = cts.Token;

            ClientConnection[] snapshot;

            lock (clientsLock)
            {
                snapshot = clients.Values.ToArray();
            }

            string json = JsonSerializer.Serialize(new
            {
                type = "BROADCAST",
                message,
                timestamp = DateTime.Now
            });

            int sentCount = 0;

            await Task.WhenAll(snapshot.Select(async client =>
            {
                try
                {
                    await SendAsync(client, json, token)
                        .ConfigureAwait(false);

                    Interlocked.Increment(ref sentCount);

                    Log($"Broadcast sent to Client {client.Id}");
                }
                catch (Exception ex)
                {
                    Log($"Broadcast failed for Client {client.Id}: " +
                        ex.Message);
                }
            })).ConfigureAwait(false);

            Log($"Broadcast delivered to {sentCount} client(s).");
        }

        // =========================
        // Connected Clients List
        // =========================

        public string[] GetConnectedClients()
        {
            lock (clientsLock)
            {
                return clients.Values
                    .Select(c => $"Client {c.Id} - {c.Address}")
                    .ToArray();
            }
        }

        private void NotifyClientsChanged()
        {
            ClientsChanged?.Invoke(GetConnectedClients());
        }

        private void Log(string message)
        {
            LogReceived?.Invoke(
                $"[{DateTime.Now:HH:mm:ss}] {message}");
        }

        // =========================
        // Stop Server Safely
        // =========================

        public async Task StopAsync()
        {
            if (!IsRunning)
                return;

            IsRunning = false;

            cts?.Cancel();

            listener?.Stop();

            if (acceptTask != null)
                await acceptTask.ConfigureAwait(false);

            ClientConnection[] snapshot;
            Task[] tasks;

            lock (clientsLock)
            {
                snapshot = clients.Values.ToArray();
                tasks = clientTasks.ToArray();
            }

            foreach (var connection in snapshot)
            {
                connection.Client.Dispose();
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);

            lock (clientsLock)
            {
                clients.Clear();
                clientTasks.Clear();
            }

            cts?.Dispose();

            cts = null;
            listener = null;
            acceptTask = null;

            NotifyClientsChanged();

            Log("Server stopped successfully.");
        }
    }
}
