using System.Text.Json;

namespace WinFormsApp2.classes;

internal static class DeviceNetworkSync
{
    internal static bool UseServer
    {
        get
        {
            var network = NetworkManager.Instance;
            if (network.IsConnected && !network.IsAuthenticated)
                throw new InvalidOperationException("Authenticate the server connection before controlling devices.");
            return network.IsAuthenticated;
        }
    }

    internal static async Task SetPowerAsync(int deviceId, bool isOn, int? roomId = null,
        CancellationToken token = default)
    {
        await SendCommandAsync(new NetworkMessage
        {
            Type = "DEVICE_CONTROL",
            RequestId = Guid.NewGuid().ToString("N"),
            DeviceId = deviceId,
            RoomId = roomId,
            IsOn = isOn
        }, token).ConfigureAwait(false);
    }

    internal static async Task SetGroupPowerAsync(IEnumerable<int> ids, bool isOn, int? roomId = null)
    {
        int confirmed = 0;
        foreach (int id in ids)
        {
            try
            {
                await SetPowerAsync(id, isOn, roomId).ConfigureAwait(false);
                confirmed++;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
                throw new InvalidOperationException($"{confirmed} device(s) confirmed. {ex.Message}", ex);
            }
        }
    }

    internal static async Task<LightingResult> ChangeLightingAsync(LightingChange change, CancellationToken token)
    {
        var values = new Dictionary<string, JsonElement>();
        if (change.Brightness is { } brightness) values["brightness"] = JsonSerializer.SerializeToElement(brightness);
        if (change.Color is { } color) values["color"] = JsonSerializer.SerializeToElement(color);
        if (change.ExpectedPower is { } power) values["expectedPower"] = JsonSerializer.SerializeToElement(power);
        if (change.ExpectedLevel is { } level) values["expectedLevel"] = JsonSerializer.SerializeToElement(level);
        if (change.ExpectedColor is { } expectedColor) values["expectedColor"] = JsonSerializer.SerializeToElement(expectedColor);

        NetworkMessage reply = await SendCommandAsync(new NetworkMessage
        {
            Type = "LIGHTING_CONTROL",
            RequestId = Guid.NewGuid().ToString("N"),
            DeviceId = change.DeviceId,
            RoomId = change.RoomId,
            IsOn = change.On,
            Action = change.Action.ToString(),
            AdditionalData = values
        }, token).ConfigureAwait(false);

        if (reply.Details is not { } details || !details.TryGetValue("matched", out int matched) ||
            !details.TryGetValue("online", out int online) || !details.TryGetValue("eligible", out int eligible) ||
            !details.TryGetValue("changed", out int changed))
            throw new InvalidOperationException("The server did not return updated lighting details. Refresh before trying again.");

        return new LightingResult(matched, online, eligible, changed);
    }

    private static async Task<NetworkMessage> SendCommandAsync(NetworkMessage message, CancellationToken token)
    {
        NetworkMessage reply = await NetworkManager.Instance.RequestAsync(message, token).ConfigureAwait(false);
        if (reply.Success != true)
            throw new InvalidOperationException(reply.Message ?? "The server rejected this command.");

        if (UserSession.IsLoggedIn)
            NotificationService.NotifyNotificationsChanged(UserSession.UserID);
        return reply;
    }
}
