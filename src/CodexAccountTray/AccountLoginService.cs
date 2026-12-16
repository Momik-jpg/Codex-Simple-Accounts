using System.Diagnostics;

namespace CodexAccountTray;

public sealed class AccountLoginService
{
    private readonly AppPaths _paths;
    private readonly AccountStore _store;
    private readonly CodexCommand _command;
    private readonly IReadOnlyDictionary<string, string?> _extraEnvironment;
    private readonly TaskRouterActivity? _taskRouterActivity;

    public AccountLoginService(
        AppPaths paths,
        AccountStore store,
        CodexCommand command,
        IReadOnlyDictionary<string, string?>? extraEnvironment = null,
        TaskRouterActivity? taskRouterActivity = null)
    {
        _paths = paths;
        _store = store;
        _command = command;
        _extraEnvironment = extraEnvironment ?? new Dictionary<string, string?>();
        _taskRouterActivity = taskRouterActivity;
    }

    public async Task LoginAsync(int accountNumber, CancellationToken cancellationToken)
    {
        using IDisposable? accountChange = _taskRouterActivity?.BeginAccountChange();
        string loginHome = _paths.LoginHome(accountNumber);
        Directory.CreateDirectory(loginHome);
        string authFile = Path.Combine(loginHome, "auth.json");
        if (File.Exists(authFile))
        {
            File.Delete(authFile);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _command.FileName,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in _command.PrefixArguments.Append("login"))
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.Environment["CODEX_HOME"] = loginHome;
        foreach ((string key, string? value) in _extraEnvironment)
        {
            startInfo.Environment[key] = value;
        }

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Codex-Anmeldung konnte nicht gestartet werden.");
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0 || !File.Exists(authFile))
            {
                throw new InvalidOperationException(
                    "Anmeldung nicht abgeschlossen. Schliesse die Anmeldung im Browser vollständig ab.");
            }

            using (await _store.CredentialLock.AcquireAsync(cancellationToken))
            {
                _store.ImportAuthFile(accountNumber, authFile);
            }
        }
        finally
        {
            if (Directory.Exists(loginHome))
            {
                Directory.Delete(loginHome, true);
            }
        }
    }
}
