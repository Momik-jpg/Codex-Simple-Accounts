using System.Text.Json;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class AgentLoopTaskStatusReaderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"agentloop-status-{Guid.NewGuid():N}");

    [Fact]
    public void Read_ReturnsWaitingTaskWithoutPromptContent()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "task-status.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            taskId = "run-42",
            status = "waiting",
            reasonCode = "usage_limit",
            reason = "Kontingent wartet auf Reset",
            lastSuccessfulRound = 2,
            updatedAt = "2030-01-02T03:04:05Z"
        }));

        AgentLoopTaskStatus? status = new AgentLoopTaskStatusReader(path).Read();

        Assert.NotNull(status);
        Assert.Equal("run-42", status.TaskId);
        Assert.Equal("Kontingent wartet auf Reset", status.Reason);
        Assert.Equal("Task wartet · Runde 2 · Kontingent wartet auf Reset", AgentLoopTaskStatusFormatter.Format(status));
    }

    [Fact]
    public void Read_InvalidOrMissingFileDoesNotBreakTheTrayApp()
    {
        string path = Path.Combine(_directory, "missing.json");
        var reader = new AgentLoopTaskStatusReader(path);
        Assert.Null(reader.Read());

        Directory.CreateDirectory(_directory);
        const string complete = """{"schemaVersion":1,"taskId":"run-42","status":"waiting","reason":"Warten"}""";
        File.WriteAllText(path, complete[..^1]);
        Assert.Null(reader.Read());

        File.WriteAllText(path, complete);
        Assert.Equal("run-42", reader.Read()?.TaskId);
    }

    [Fact]
    public void Read_RejectsAnOversizedStatusAndRecoversWhenItIsReplaced()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "task-status.json");
        const string status = """{"schemaVersion":1,"taskId":"run-42","status":"waiting","reason":"Warten"}""";
        const int maxStatusBytes = 64 * 1024;
        var reader = new AgentLoopTaskStatusReader(path);

        // The payload is otherwise valid JSON. Trailing whitespace makes its
        // size precisely one byte beyond (or exactly at) the supported bound.
        File.WriteAllText(path, status.PadRight(maxStatusBytes + 1));
        Assert.Null(reader.Read());

        File.WriteAllText(path, status.PadRight(maxStatusBytes));
        Assert.Equal("run-42", reader.Read()?.TaskId);
    }

    [Fact]
    public void Read_PreservesSupportForStatusFilesWithAnEncodingMarker()
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "task-status.json");
        const string status = """{"schemaVersion":1,"taskId":"run-42","status":"waiting","reason":"Nächste Runde"}""";
        File.WriteAllText(path, status, System.Text.Encoding.Unicode);
        var reader = new AgentLoopTaskStatusReader(path);
        Assert.Equal("Nächste Runde", reader.Read()?.Reason);

        // Fewer than 64 Ki characters, but more than 64 KiB in UTF-16.
        File.WriteAllText(path, status.PadRight(40 * 1024), System.Text.Encoding.Unicode);
        Assert.Null(reader.Read());
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
