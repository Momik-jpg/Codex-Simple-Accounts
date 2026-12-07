using System.Text.Json;

namespace CodexAccountTray;

public static class AccountProfileReader
{
    public static string? ReadName(byte[] auth)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(auth);
            JsonElement tokens = ReadProperty(document.RootElement, "tokens");
            string? token = ReadString(ReadProperty(tokens, "id_token"));
            if (string.IsNullOrWhiteSpace(token))
            {
                return null;
            }

            string[] parts = token.Split('.');
            if (parts.Length < 2)
            {
                return null;
            }
            byte[] payload = DecodeBase64Url(parts[1]);
            try
            {
                using JsonDocument claims = JsonDocument.Parse(payload);
                JsonElement root = claims.RootElement;
                JsonElement profile = ReadProperty(root, "https://api.openai.com/profile");
                return Clean(ReadString(ReadProperty(profile, "name")))
                    ?? Clean(ReadString(ReadProperty(root, "name")));
            }
            finally
            {
                Array.Clear(payload);
            }
        }
        catch (Exception exception) when (
            exception is JsonException or FormatException)
        {
            return null;
        }
    }

    public static string? ReadAccountId(byte[] auth)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(auth);
            JsonElement tokens = ReadProperty(document.RootElement, "tokens");
            string? accountId = ReadString(ReadProperty(tokens, "account_id"));
            return string.IsNullOrWhiteSpace(accountId) ? null : accountId;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement ReadProperty(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out JsonElement value)
            ? value
            : default;

    private static string? ReadString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] DecodeBase64Url(string value)
    {
        string base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        return Convert.FromBase64String(base64);
    }
}
