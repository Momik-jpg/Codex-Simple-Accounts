using System.Diagnostics;

namespace CodexAccountTray;

public sealed class TrayApplicationContext : ApplicationContext, IDisposable
{
    private static readonly Color MenuBackground = Color.FromArgb(36, 39, 42);
    private static readonly Color MenuForeground = Color.FromArgb(245, 245, 242);

    private readonly AccountStore _accountStore;
    private readonly AccountLoginService _loginService;
    private readonly ICodexProcessManager _processManager;
    private readonly LimitMonitor _monitor;
    private readonly SynchronizationContext _uiContext;
    private readonly Icon _icon;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly AccountManagerForm _managerForm;
    private readonly HotkeyWindow _hotkey;
    private readonly AppSettingsStore _settingsStore;
    private readonly TaskRouterActivity _taskRouterActivity;
    private readonly Action<Form>? _openTaskRouter;
    private readonly AgentLoopTaskStatusReader _taskStatusReader;
    private readonly ChatGptStartDetector _chatGptDetector;
    private readonly System.Windows.Forms.Timer _chatGptTimer;
    private string _lastTaskStatusKey = string.Empty;
    private bool _disposed;

    public TrayApplicationContext(
        AccountStore accountStore,
        AccountLoginService loginService,
        ICodexProcessManager processManager,
        LimitMonitor monitor,
        AppSettingsStore settingsStore,
        Func<bool>? isChatGptRunning = null,
        bool showOnStart = false,
        AgentLoopTaskStatusReader? taskStatusReader = null,
        TaskRouterActivity? taskRouterActivity = null,
        Action<Form>? openTaskRouter = null)
    {
        _accountStore = accountStore;
        _loginService = loginService;
        _processManager = processManager;
        _monitor = monitor;
        _settingsStore = settingsStore;
        _taskRouterActivity = taskRouterActivity ?? new TaskRouterActivity();
        _openTaskRouter = openTaskRouter;
        _taskStatusReader = taskStatusReader ?? new AgentLoopTaskStatusReader();
        _chatGptDetector = new ChatGptStartDetector(isChatGptRunning ?? IsChatGptRunning);
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _icon = IconFactory.CreateTrayIcon();
        _menu = new ContextMenuStrip
        {
            BackColor = MenuBackground,
            ForeColor = MenuForeground,
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f),
            Renderer = new DarkMenuRenderer()
        };
        _menu.Opening += (_, _) => RebuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "Codex-Konten",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _managerForm = new AccountManagerForm(
            accountStore,
            loginService,
            processManager,
            monitor,
            settingsStore,
            _icon,
            _taskRouterActivity);
        MainForm = _managerForm;
        _notifyIcon.DoubleClick += (_, _) => _managerForm.ShowWindow();
        _monitor.LimitsUpdated += OnLimitsUpdated;
        _monitor.Notice += OnNotice;
        _taskRouterActivity.Changed += OnTaskRouterActivityChanged;
        _hotkey = new HotkeyWindow(() => _ = RefreshLimitsAsync());
        if (!_hotkey.IsRegistered)
        {
            ShowNotice("Strg+Alt+R ist bereits durch ein anderes Programm belegt.");
        }

        RebuildMenu();
        _monitor.Start();
        _chatGptTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _chatGptTimer.Tick += OnChatGptCheck;
        _chatGptTimer.Start();
        if (showOnStart)
        {
            _managerForm.ShowWindow();
        }
    }

    public new void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _monitor.LimitsUpdated -= OnLimitsUpdated;
        _monitor.Notice -= OnNotice;
        _taskRouterActivity.Changed -= OnTaskRouterActivityChanged;
        _chatGptTimer.Stop();
        _chatGptTimer.Tick -= OnChatGptCheck;
        _chatGptTimer.Dispose();
        _hotkey.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _managerForm.Dispose();
        _icon.Dispose();
        base.Dispose();
    }

    private void RebuildMenu()
    {
        _menu.Items.Clear();
        var heading = new ToolStripMenuItem("Codex-Konten")
        {
            Enabled = false,
            Font = new Font("Segoe UI Semibold", 10.5f)
        };
        _menu.Items.Add(heading);
        if (_openTaskRouter is not null)
        {
            bool routerActive = _taskRouterActivity.IsActive;
            var autoTask = new ToolStripMenuItem(routerActive
                ? "Auto-Aufgabe läuft · anzeigen"
                : "Neue Auto-Aufgabe …")
            {
                Enabled = true,
                ForeColor = routerActive ? Color.FromArgb(108, 201, 145) : Color.FromArgb(112, 170, 240),
                Font = new Font("Segoe UI Semibold", 9.5f),
                ToolTipText = routerActive
                    ? "Aktiven Lauf anzeigen; CODEX_HOME bleibt vor Kontowechseln geschützt."
                    : "Auftrag einstufen und in einer neuen Codex-Sitzung starten."
            };
            autoTask.Click += (_, _) =>
            {
                _managerForm.ShowWindow();
                _openTaskRouter(_managerForm);
            };
            _menu.Items.Add(autoTask);
        }
        else if (_taskRouterActivity.IsActive)
        {
            _menu.Items.Add(new ToolStripMenuItem("Auto-Aufgabe läuft · Kontowechsel gesperrt")
            {
                Enabled = false,
                ForeColor = Color.FromArgb(108, 201, 145)
            });
        }
        _menu.Items.Add(new ToolStripSeparator());

        var limitsSnapshot = _monitor.Current;
        foreach (int account in _accountStore.AccountNumbers)
        {
            _menu.Items.Add(CreateAccountItem(account, limitsSnapshot));
        }
        bool accountActivity = _taskRouterActivity.IsBusy;
        var addAccount = new ToolStripMenuItem("Konto hinzufügen")
        {
            Enabled = !accountActivity,
            ToolTipText = accountActivity
                ? "Während einer laufenden Kontoaktion oder Auto-Aufgabe gesperrt."
                : "Ein weiteres Codex-Konto anmelden."
        };
        addAccount.Click += async (_, _) => await LoginAsync(_accountStore.NextAccountNumber());
        _menu.Items.Add(addAccount);

        AgentLoopTaskStatus? taskStatus = _taskStatusReader.Read();
        _lastTaskStatusKey = TaskStatusKey(taskStatus);
        if (taskStatus is not null)
        {
            _menu.Items.Add(new ToolStripSeparator());
            var waitingTask = new ToolStripMenuItem(AgentLoopTaskStatusFormatter.Format(taskStatus))
            {
                Enabled = false,
                AutoSize = true,
                ToolTipText = $"AgentLoop-Task {taskStatus.TaskId} wartet. Fortsetzung erfolgt ausschliesslich in AgentLoop."
            };
            _menu.Items.Add(waitingTask);
        }

        _menu.Items.Add(new ToolStripSeparator());
        var refresh = new ToolStripMenuItem("Limits jetzt aktualisieren    Strg+Alt+R");
        refresh.Click += async (_, _) => await RefreshLimitsAsync();
        _menu.Items.Add(refresh);

        string autoSwapText = _taskRouterActivity.IsActive
            ? "Auto-Swap gesperrt · Auto-Aufgabe läuft"
            : accountActivity
                ? "Auto-Swap pausiert · Kontoaktion läuft"
                : "Auto-Swap: Limit 1 ≤1 % · Limit 2 0 %";
        var autoSwap = new ToolStripMenuItem(autoSwapText)
        {
            Checked = _settingsStore.IsAutoSwitchEnabled(),
            CheckOnClick = true,
            Enabled = !accountActivity,
            ToolTipText = accountActivity
                ? "Nach Ende der laufenden Aktion wieder verfügbar."
                : "Automatischen Kontowechsel ein- oder ausschalten."
        };
        autoSwap.CheckedChanged += (_, _) =>
        {
            bool current = _settingsStore.IsAutoSwitchEnabled();
            if (_taskRouterActivity.IsBusy)
            {
                autoSwap.Checked = current;
                ShowNotice(_taskRouterActivity.IsActive
                    ? "Auto-Swap ist während einer Auto-Aufgabe gesperrt."
                    : "Auto-Swap ist während der laufenden Kontoaktion gesperrt.");
                return;
            }
            if (current == autoSwap.Checked) return;
            if (!_settingsStore.TrySetAutoSwitchEnabled(autoSwap.Checked))
            {
                autoSwap.Checked = _settingsStore.IsAutoSwitchEnabled();
                ShowNotice("Auto-Swap konnte nicht gespeichert werden.");
            }
            else
            {
                _managerForm.RefreshView();
            }
        };
        _menu.Items.Add(autoSwap);

        var manage = new ToolStripMenuItem("Konten verwalten");
        manage.Click += (_, _) => _managerForm.ShowWindow();
        _menu.Items.Add(manage);

        if (_processManager is ISmoothSwitchControl)
        {
            var emergency = new ToolStripMenuItem("Notfall AUS");
            emergency.ForeColor = Color.FromArgb(235, 105, 110);
            emergency.Click += async (_, _) => await EmergencyStopAsync();
            _menu.Items.Add(emergency);
        }

        var exit = new ToolStripMenuItem("Beenden");
        exit.Click += (_, _) => ExitApplication();
        _menu.Items.Add(exit);
    }

    internal static ToolStripMenuItem CreateLiteralAccountMenuItem(string text) =>
        new(text.Replace("&", "&&", StringComparison.Ordinal))
        {
            AccessibleName = text,
            AutoSize = true,
            Padding = new Padding(8, 6, 8, 6)
        };

    private ToolStripMenuItem CreateAccountItem(int account, IReadOnlyDictionary<int, AccountLimits> limitsSnapshot)
    {
        bool accountActivity = _taskRouterActivity.IsBusy;
        AccountSummary info = _accountStore.DescribeAccount(account);
        bool loggedIn = info.State == AccountLoginState.Available;
        bool hasSavedLogin = info.State != AccountLoginState.Missing;
        bool unreadable = info.State == AccountLoginState.Unreadable;
        bool active = loggedIn && _processManager.ActiveAccount == account;
        bool pending = loggedIn && _processManager.PendingAccount == account;
        limitsSnapshot.TryGetValue(account, out AccountLimits? limits);
        if (unreadable)
        {
            limits = null;
        }
        string status = unreadable
            ? "Kontodaten nicht lesbar"
            : pending
            ? "ChatGPT wird neu gestartet"
            : active ? "Aktiv" : loggedIn ? "Angemeldet" : "Nicht angemeldet";
        string text = $"{info.DisplayName}  ·  {status}\n" +
                      LimitTextFormatter.FormatSnapshot(limits, TimeZoneInfo.Local);
        var item = CreateLiteralAccountMenuItem(text);

        if (loggedIn)
        {
            var start = new ToolStripMenuItem("Codex-App öffnen")
            {
                Enabled = !accountActivity
            };
            start.Click += async (_, _) => await StartAccountAsync(account);
            item.DropDownItems.Add(start);
        }

        var login = new ToolStripMenuItem(hasSavedLogin ? "Neu anmelden" : "Anmelden")
        {
            Enabled = !accountActivity
        };
        login.Click += async (_, _) => await LoginAsync(account);
        item.DropDownItems.Add(login);
        if (hasSavedLogin)
        {
            var logout = new ToolStripMenuItem("Abmelden")
            {
                Enabled = !accountActivity
            };
            logout.Click += async (_, _) => await LogoutAsync(account);
            item.DropDownItems.Add(logout);
        }
        return item;
    }

    private async Task RefreshLimitsAsync()
    {
        try
        {
            await _monitor.RefreshAsync(CancellationToken.None);
            _uiContext.Post(_ =>
            {
                RebuildMenu();
                _managerForm.RefreshView();
            }, null);
        }
        catch (Exception exception)
        {
            ShowNotice($"Limitabfrage fehlgeschlagen: {exception.Message}");
        }
    }

    private async Task StartAccountAsync(int account)
    {
        try
        {
            await _processManager.StartAsync(account, resumeLast: false, CancellationToken.None);
            RebuildMenu();
        }
        catch (Exception exception)
        {
            ShowNotice(exception.Message);
        }
    }

    private async Task LoginAsync(int account)
    {
        try
        {
            await _loginService.LoginAsync(account, CancellationToken.None);
            await RefreshLimitsAsync();
        }
        catch (Exception exception)
        {
            ShowNotice(exception.Message);
        }
    }

    private async Task LogoutAsync(int account)
    {
        if (MessageBox.Show(
                $"{_accountStore.DisplayName(account)} abmelden? Die lokal gespeicherten Anmeldedaten werden gelöscht.",
                "Konto abmelden",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            if (_processManager is ISmoothSwitchControl control)
            {
                await control.LogoutAsync(account, CancellationToken.None);
            }
            else
            {
                using (await _accountStore.CredentialLock.AcquireAsync(CancellationToken.None))
                {
                    _accountStore.Remove(account);
                }
            }
            RebuildMenu();
            _managerForm.RefreshView();
        }
        catch (Exception exception)
        {
            ShowNotice(exception.Message);
        }
    }

    private async Task EmergencyStopAsync()
    {
        if (_processManager is not ISmoothSwitchControl control ||
            MessageBox.Show(
                "Kontowechsel abbrechen und Auto-Swap ausschalten? ChatGPT bleibt offen.",
                "Notfall AUS",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }
        string? message = null;
        try
        {
            bool persisted = await _settingsStore.StopAutomaticSwitchesAsync(
                () => control.EmergencyStopAsync(CancellationToken.None));
            if (!persisted) message = "Auto-Swap ist für diese Sitzung aus. Die Einstellung konnte nicht gespeichert werden.";
        }
        catch (Exception)
        {
            message = "Auto-Swap ist für diese Sitzung aus. Der laufende Wechsel konnte nicht vollständig gestoppt werden.";
        }
        RebuildMenu();
        _managerForm.RefreshView();
        if (message is not null) ShowNotice(message);
    }

    private void OnLimitsUpdated(object? sender, EventArgs eventArgs)
    {
        _uiContext.Post(_ => RebuildMenu(), null);
    }

    private void OnTaskRouterActivityChanged(object? sender, EventArgs eventArgs)
    {
        _uiContext.Post(_ =>
        {
            RebuildMenu();
            _managerForm.RefreshView();
        }, null);
    }

    private void OnChatGptCheck(object? sender, EventArgs eventArgs)
    {
        AgentLoopTaskStatus? taskStatus = _taskStatusReader.Read();
        string taskStatusKey = TaskStatusKey(taskStatus);
        if (!string.Equals(taskStatusKey, _lastTaskStatusKey, StringComparison.Ordinal))
        {
            RebuildMenu();
        }
        if (_chatGptDetector.Observe())
        {
            if (_processManager is ISmoothSwitchControl control)
            {
                control.SynchronizeActiveAccount();
            }
            _managerForm.ShowWindow();
        }
    }

    private static string TaskStatusKey(AgentLoopTaskStatus? status) => status is null
        ? string.Empty
        : $"{status.TaskId}|{status.ReasonCode}|{status.LastSuccessfulRound}|{status.UpdatedAt:O}";

    private static bool IsChatGptRunning()
    {
        Process[] processes = Process.GetProcessesByName("ChatGPT");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    private void OnNotice(object? sender, string message)
    {
        ShowNotice(message);
    }

    private void ShowNotice(string message)
    {
        _uiContext.Post(_ => _notifyIcon.ShowBalloonTip(5000, "Codex-Konten", message, ToolTipIcon.Info), null);
    }

    private void ExitApplication()
    {
        _notifyIcon.Visible = false;
        ExitThread();
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs eventArgs)
        {
            Color requested = eventArgs.Item.ForeColor.IsEmpty ? MenuForeground : eventArgs.Item.ForeColor;
            eventArgs.TextColor = eventArgs.Item.Enabled
                ? requested
                : requested != MenuForeground
                    ? requested
                    : Color.FromArgb(145, 150, 153);
            base.OnRenderItemText(eventArgs);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => MenuBackground;
        public override Color MenuItemSelected => Color.FromArgb(48, 52, 56);
        public override Color MenuItemBorder => Color.FromArgb(70, 75, 79);
        public override Color ImageMarginGradientBegin => MenuBackground;
        public override Color ImageMarginGradientMiddle => MenuBackground;
        public override Color ImageMarginGradientEnd => MenuBackground;
        public override Color SeparatorDark => Color.FromArgb(60, 64, 68);
        public override Color SeparatorLight => Color.FromArgb(60, 64, 68);
    }
}
