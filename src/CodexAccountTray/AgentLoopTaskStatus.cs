using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodexAccountTray;

public sealed record AgentLoopTaskStatus(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reasonCode")] string ReasonCode,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("lastSuccessfulRound")] int LastSuccessfulRound,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt);

public sealed class AgentLoopTaskStatusReader
{
    // The tray polls this compact status record on its UI thread.
    private const int MaxStatusBytes = 64 * 1024;

    public AgentLoopTaskStatusReader(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(
            WindowsUserProfile.LocalAppData(),
            "AgentLoop",
            "task-status.json");
    }

    public string Path { get; }

    public AgentLoopTaskStatus? Read()
    {
        try
        {
            using FileStream stream = File.OpenRead(Path);
            long length = stream.Length;
            if (length == 0 || length > MaxStatusBytes)
            {
                return null;
            }

            // Bound the read itself as well as the initial size check. If a
            // writer has extended the file, let the next poll read the new record.
            var buffer = new byte[(int)length + 1];
            int count = stream.ReadAtLeast(buffer, buffer.Length, false);
            if (count == 0 || count == buffer.Length)
            {
                return null;
            }

            using var data = new MemoryStream(buffer, 0, count, writable: false);
            using var reader = new StreamReader(data, detectEncodingFromByteOrderMarks: true);
            AgentLoopTaskStatus? status = JsonSerializer.Deserialize<AgentLoopTaskStatus>(
                reader.ReadToEnd());
            return status is
            {
                SchemaVersion: 1,
                Status: "waiting",
                TaskId.Length: > 0,
                Reason.Length: > 0
            }
                ? status
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

public static class AgentLoopTaskStatusFormatter
{
    public static string Format(AgentLoopTaskStatus? status)
    {
        if (status is null)
        {
            return "Kein wartender AgentLoop-Task";
        }
        string round = status.LastSuccessfulRound > 0
            ? $" · Runde {status.LastSuccessfulRound}"
            : string.Empty;
        return $"Task wartet{round} · {status.Reason}";
    }
}
