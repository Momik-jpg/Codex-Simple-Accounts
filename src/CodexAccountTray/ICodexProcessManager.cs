namespace CodexAccountTray;

public interface ICodexProcessManager
{
    bool IsRunning { get; }
    int? ActiveAccount { get; }
    int? PendingAccount { get; }
    int? LastAccount { get; }
    string ActiveCodexHome { get; }
    event EventHandler? ProcessExited;
    Task StartAsync(int accountNumber, bool resumeLast, CancellationToken cancellationToken);
}
