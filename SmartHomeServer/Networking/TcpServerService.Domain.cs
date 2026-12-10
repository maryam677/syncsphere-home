using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace SmartHomeServer.Networking;

public partial class TcpServerService
{
    private const int ReplayCapacityPerPartition = 512;
    private static readonly TimeSpan ReplayWindow = TimeSpan.FromMinutes(10);

    private readonly SmartHomeCommands commands;
    private readonly SemaphoreSlim authenticationSlots = new(4, 4);
    private readonly CommandPartition[] commandPartitions =
        Enumerable.Range(0, 64).Select(_ => new CommandPartition()).ToArray();

    private sealed record ReplayEntry(string Fingerprint, string Message, object? Details, DateTimeOffset Expires);

    private sealed class CommandPartition
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public Dictionary<(int UserId, string RequestId), ReplayEntry> Recent { get; } = new();
    }

    public TcpServerService() : this(SmartHomeCommands.DefaultConnectionString) { }

    public TcpServerService(string connectionString)
    {
        commands = new SmartHomeCommands(connectionString);
    }

    private async Task ProcessMessageAsync(ClientConnection connection, string message, CancellationToken token)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(message);
        }
        catch (JsonException)
        {
            await RejectJsonAsync(connection, token).ConfigureAwait(false);
            return;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                await RejectJsonAsync(connection, token).ConfigureAwait(false);
                return;
            }

            string? requestId = root.TryGetProperty("requestId", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetString() : null;
            string type = root.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String
                ? kind.GetString()?.Trim().ToUpperInvariant() ?? "" : "";
            string safeId = ValidRequestId(requestId) ? $" ({requestId})" : "";

            switch (type)
            {
                case "PING":
                    Log($"Received PING from Client {connection.Id}{safeId}");
                    await ReplyAsync(connection, requestId, true, "Server is online", token, "PONG").ConfigureAwait(false);
                    return;

                case "MESSAGE":
                    Log($"Received MESSAGE from Client {connection.Id}{safeId}");
                    await ReplyAsync(connection, requestId, true, "Message received successfully", token).ConfigureAwait(false);
                    return;

                case "AUTH":
                case "ENERGY_SETTINGS_CHANGED":
                case "NOTIFICATIONS_CHANGED":
                case "LIGHTING_CONTROL":
                case "DEVICE_CONTROL":
                case "DEVICE_UPDATE":
                case "SECURITY_ALERT":
                case "SECURITY_EVENT":
                    // Never write the raw request, credentials, or alert contents to the activity log.
                    Log($"Received {type} from Client {connection.Id}{safeId}");
                    break;

                default:
                    Log($"Received unsupported request from Client {connection.Id}{safeId}");
                    await ReplyAsync(connection, requestId, false, "Unsupported request type", token).ConfigureAwait(false);
                    return;
            }

            try
            {
                if (!ValidRequestId(requestId))
                    throw new DomainRequestException("A requestId of 1–64 ASCII letters, digits, dots, underscores or hyphens is required.");
                var properties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty property in root.EnumerateObject())
                    if (!properties.Add(property.Name))
                        throw new DomainRequestException("Duplicate JSON fields are not allowed.");

                if (type == "AUTH")
                {
                    await AuthenticateAsync(connection, root, requestId!, token).ConfigureAwait(false);
                    return;
                }

                int userId = Volatile.Read(ref connection.UserId);
                if (userId <= 0)
                    throw new DomainRequestException("Authenticate before sending Smart Home requests.");

                await ProcessDomainAsync(connection, userId, type, requestId!, message, root, token)
                    .ConfigureAwait(false);
            }
            catch (DomainRequestException ex)
            {
                Log($"Rejected {type} from Client {connection.Id}{safeId}: {ex.Message}");
                await ReplyAsync(connection, requestId, false, ex.Message, token).ConfigureAwait(false);
            }
            catch (SqlException ex) when (!token.IsCancellationRequested)
            {
                Log($"Database error for {type} from Client {connection.Id}{safeId} (SQL {ex.Number}).");
                await ReplyAsync(connection, requestId, false, "Database operation failed.", token).ConfigureAwait(false);
            }
        }
    }

    private async Task AuthenticateAsync(ClientConnection connection, JsonElement request, string requestId,
        CancellationToken token)
    {
        if (connection.Client.Client.RemoteEndPoint is not IPEndPoint peer || !IPAddress.IsLoopback(peer.Address))
            throw new DomainRequestException("Password authentication requires a loopback connection.");
        if (Volatile.Read(ref connection.UserId) != 0)
            throw new DomainRequestException("This connection is already authenticated.");
        if (connection.FailedAuthenticationAttempts >= 5)
            throw new DomainRequestException("Authentication attempt limit reached.");

        int? userId;
        await authenticationSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            userId = await commands.AuthenticateAsync(request, token).ConfigureAwait(false);
        }
        finally
        {
            authenticationSlots.Release();
        }

        if (userId is null)
        {
            connection.FailedAuthenticationAttempts++;
            throw new DomainRequestException("Invalid account credentials.");
        }

        await ReplyAsync(connection, requestId, true, "Authenticated.", token).ConfigureAwait(false);
        Volatile.Write(ref connection.UserId, userId.Value);
        Log($"Client {connection.Id} authenticated as account {userId.Value}.");
    }

    private async Task ProcessDomainAsync(ClientConnection connection, int userId, string type, string requestId,
        string message, JsonElement request, CancellationToken token)
    {
        var partition = commandPartitions[userId % commandPartitions.Length];
        var key = (userId, requestId);
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message)));

        await partition.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (var expired in partition.Recent.Where(entry => entry.Value.Expires <= now).Select(entry => entry.Key).ToArray())
                partition.Recent.Remove(expired);

            if (partition.Recent.TryGetValue(key, out ReplayEntry? prior))
            {
                if (prior.Fingerprint != fingerprint)
                    throw new DomainRequestException("requestId was already used for a different request.");

                Log($"Replayed {type} result for Client {connection.Id} ({requestId}).");
                await ReplyAsync(connection, requestId, true, prior.Message, token, details: prior.Details).ConfigureAwait(false);
                return;
            }

            if (partition.Recent.Count >= ReplayCapacityPerPartition)
                throw new DomainRequestException("Smart Home request limit reached. Retry later.");

            DomainResult result = await commands.ExecuteAsync(userId, type, requestId, request, token).ConfigureAwait(false);
            partition.Recent.Add(key, new ReplayEntry(fingerprint, result.Message, result.Details, DateTimeOffset.UtcNow + ReplayWindow));
            Log($"Processed {type} for Client {connection.Id} ({requestId}): {result.Message}");
            try
            {
                await ReplyAsync(connection, requestId, true, result.Message, token, details: result.Details).ConfigureAwait(false);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    await PublishAccountEventAsync(connection, userId, type, requestId, result.Event, token).ConfigureAwait(false);
            }
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    private async Task PublishAccountEventAsync(ClientConnection origin, int userId, string command,
        string requestId, object outgoing, CancellationToken token)
    {
        ClientConnection[] recipients;
        lock (clientsLock)
            recipients = clients.Values.Where(c => c.Id != origin.Id && Volatile.Read(ref c.UserId) == userId).ToArray();

        string json = JsonSerializer.Serialize(outgoing);
        await Task.WhenAll(recipients.Select(async peer =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await SendAsync(peer, json, deadline.Token).ConfigureAwait(false);
                Log($"Sent {command} event ({requestId}) to Client {peer.Id}.");
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or OperationCanceledException)
            {
                // A cancelled write could have sent a partial frame. Close rather than reuse the stream.
                peer.Client.Dispose();
                if (!token.IsCancellationRequested)
                    Log($"Event delivery failed for Client {peer.Id} ({requestId}): {ex.GetType().Name}.");
            }
        })).ConfigureAwait(false);
    }

    private async Task RejectJsonAsync(ClientConnection connection, CancellationToken token)
    {
        Log($"Received invalid JSON from Client {connection.Id}.");
        await ReplyAsync(connection, null, false, "Invalid JSON message", token, "ERROR").ConfigureAwait(false);
    }

    private async Task ReplyAsync(ClientConnection connection, string? requestId, bool success, string message,
        CancellationToken token, string type = "RESPONSE", object? details = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        await SendAsync(connection, JsonSerializer.Serialize(new { type, requestId, success, message, details }), deadline.Token)
            .ConfigureAwait(false);
        Log($"{type} sent to Client {connection.Id} (success={success}).");
    }

    private static bool ValidRequestId(string? value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}

