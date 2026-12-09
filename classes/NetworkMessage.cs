using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFormsApp2.classes
{
    public class NetworkMessage
    {
        private static readonly JsonSerializerOptions DeserializeOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString
        };

        [JsonPropertyName("type")]
        public string Type { get; set; } = "MESSAGE";

        [JsonPropertyName("requestId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RequestId { get; set; }

        [JsonPropertyName("deviceId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? DeviceId { get; set; }

        [JsonPropertyName("roomId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RoomId { get; set; }

        [JsonPropertyName("roomName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RoomName { get; set; }

        [JsonPropertyName("deviceName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DeviceName { get; set; }

        [JsonPropertyName("isOn")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsOn { get; set; }

        [JsonPropertyName("isOnline")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsOnline { get; set; }

        [JsonPropertyName("action")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Action { get; set; }

        [JsonPropertyName("status")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Status { get; set; }

        [JsonPropertyName("success")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Success { get; set; }

        [JsonPropertyName("title")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Title { get; set; }

        [JsonPropertyName("severity")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Severity { get; set; }

        [JsonPropertyName("eventType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? EventType { get; set; }

        [JsonPropertyName("zoneId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ZoneId { get; set; }

        [JsonPropertyName("zoneName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ZoneName { get; set; }

        [JsonPropertyName("notificationType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? NotificationType { get; set; }

        [JsonPropertyName("message")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Message { get; set; }

        [JsonPropertyName("content")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Content { get; set; }

        [JsonPropertyName("timestamp")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Timestamp { get; set; }

        [JsonPropertyName("details")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, int>? Details { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? AdditionalData { get; set; }

        public string ToJsonLine()
        {
            return JsonSerializer.Serialize(this) + "\n";
        }

        public string? GetExtraString(params string[] propertyNames)
        {
            if (AdditionalData == null || AdditionalData.Count == 0)
                return null;

            foreach (string name in propertyNames)
            {
                if (TryGetExtraElement(name, out JsonElement element))
                {
                    string? value = ReadElementAsString(element);
                    if (!string.IsNullOrWhiteSpace(value))
                        return value;
                }
            }

            return null;
        }

        public int? GetExtraInt(params string[] propertyNames)
        {
            if (AdditionalData == null || AdditionalData.Count == 0)
                return null;

            foreach (string name in propertyNames)
            {
                if (TryGetExtraElement(name, out JsonElement element))
                {
                    int? value = ReadElementAsInt(element);
                    if (value.HasValue)
                        return value;
                }
            }

            return null;
        }

        public bool? GetExtraBool(params string[] propertyNames)
        {
            if (AdditionalData == null || AdditionalData.Count == 0)
                return null;

            foreach (string name in propertyNames)
            {
                if (TryGetExtraElement(name, out JsonElement element))
                {
                    bool? value = ReadElementAsBool(element);
                    if (value.HasValue)
                        return value;
                }
            }

            return null;
        }

        public DateTime ResolveTimestamp()
        {
            if (!string.IsNullOrWhiteSpace(Timestamp) &&
                DateTime.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime parsed))
            {
                return parsed;
            }

            if (TryGetExtraElement("timestamp", out JsonElement element) ||
                TryGetExtraElement("time", out element) ||
                TryGetExtraElement("createdAt", out element))
            {
                if (element.ValueKind == JsonValueKind.String &&
                    DateTime.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime extraParsed))
                {
                    return extraParsed;
                }

                if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out long unix))
                {
                    try
                    {
                        return unix > 10_000_000_000L
                            ? DateTimeOffset.FromUnixTimeMilliseconds(unix).LocalDateTime
                            : DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
                    }
                    catch
                    {
                        // Fall through to current local time.
                    }
                }
            }

            return DateTime.Now;
        }

        public static NetworkMessage? FromJson(string jsonLine)
        {
            if (string.IsNullOrWhiteSpace(jsonLine))
                return null;

            string trimmed = jsonLine.Trim();

            try
            {
                NetworkMessage? deserialized = JsonSerializer.Deserialize<NetworkMessage>(trimmed, DeserializeOptions);
                if (deserialized != null)
                    return deserialized;
            }
            catch
            {
                // Fall back to flexible JSON document parsing before treating as RAW text.
            }

            if (TryParseFlexibleJson(trimmed, out NetworkMessage? flexible))
                return flexible;

            return new NetworkMessage { Type = "RAW", Content = trimmed };
        }

        private bool TryGetExtraElement(string propertyName, out JsonElement element)
        {
            element = default;
            if (AdditionalData == null)
                return false;

            if (AdditionalData.TryGetValue(propertyName, out element))
                return true;

            foreach (KeyValuePair<string, JsonElement> pair in AdditionalData)
            {
                if (string.Equals(pair.Key, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    element = pair.Value;
                    return true;
                }
            }

            return false;
        }

        private static bool TryParseFlexibleJson(string json, out NetworkMessage? message)
        {
            message = null;
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return false;

                var result = new NetworkMessage();
                var extras = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    switch (property.Name.ToLowerInvariant())
                    {
                        case "type":
                            result.Type = ReadElementAsString(property.Value) ?? "MESSAGE";
                            break;
                        case "requestid":
                            result.RequestId = ReadElementAsString(property.Value);
                            break;
                        case "deviceid":
                            result.DeviceId = ReadElementAsInt(property.Value);
                            break;
                        case "roomid":
                            result.RoomId = ReadElementAsInt(property.Value);
                            break;
                        case "roomname":
                            result.RoomName = ReadElementAsString(property.Value);
                            break;
                        case "devicename":
                            result.DeviceName = ReadElementAsString(property.Value);
                            break;
                        case "ison":
                            result.IsOn = ReadElementAsBool(property.Value);
                            break;
                        case "isonline":
                            result.IsOnline = ReadElementAsBool(property.Value);
                            break;
                        case "action":
                            result.Action = ReadElementAsString(property.Value);
                            break;
                        case "status":
                            result.Status = ReadElementAsString(property.Value);
                            break;
                        case "success":
                            result.Success = ReadElementAsBool(property.Value);
                            break;
                        case "title":
                            result.Title = ReadElementAsString(property.Value);
                            break;
                        case "severity":
                            result.Severity = ReadElementAsString(property.Value);
                            break;
                        case "eventtype":
                            result.EventType = ReadElementAsString(property.Value);
                            break;
                        case "zoneid":
                            result.ZoneId = ReadElementAsInt(property.Value);
                            break;
                        case "zonename":
                            result.ZoneName = ReadElementAsString(property.Value);
                            break;
                        case "notificationtype":
                            result.NotificationType = ReadElementAsString(property.Value);
                            break;
                        case "message":
                            result.Message = ReadElementAsString(property.Value);
                            break;
                        case "content":
                            result.Content = ReadElementAsString(property.Value);
                            break;
                        case "timestamp":
                            result.Timestamp = ReadElementAsString(property.Value);
                            break;
                        default:
                            extras[property.Name] = property.Value.Clone();
                            break;
                    }
                }

                if (extras.Count > 0)
                    result.AdditionalData = extras;

                message = result;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string? ReadElementAsString(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => element.ToString(),
                _ => null
            };
        }

        private static int? ReadElementAsInt(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int num))
                return num;

            if (element.ValueKind == JsonValueKind.String &&
                int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }

            return null;
        }

        private static bool? ReadElementAsBool(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.True)
                return true;

            if (element.ValueKind == JsonValueKind.False)
                return false;

            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int num))
                return num != 0;

            if (element.ValueKind == JsonValueKind.String)
            {
                string? raw = element.GetString()?.Trim();
                if (bool.TryParse(raw, out bool parsed))
                    return parsed;

                if (string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (string.Equals(raw, "0", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return null;
        }
    }
}
