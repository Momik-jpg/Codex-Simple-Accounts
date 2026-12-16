using CodexAccountTray;

namespace CodexAccountTray.Tests;

/// <summary>A process manager fixture that never starts Codex.</summary>
internal sealed class IdleProcessManager(string activeCodexHome) : ICodexProcessManager
{
    public bool IsRunning => false;
    public int? ActiveAccount => null;
    public int? PendingAccount => null;
    public int? LastAccount => null;
    public string ActiveCodexHome { get; } = activeCodexHome;
    public event EventHandler? ProcessExited { add { } remove { } }

    public Task StartAsync(int accountNumber, bool resumeLast, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The idle fixture never starts Codex.");
}
