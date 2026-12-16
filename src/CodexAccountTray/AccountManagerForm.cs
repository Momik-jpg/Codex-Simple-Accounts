namespace CodexAccountTray;

public sealed class AccountManagerForm : Form
{
    private static readonly Color Background = Color.FromArgb(17, 20, 24);
    private static readonly Color Card = Color.FromArgb(27, 32, 38);
    private static readonly Color Muted = Color.FromArgb(151, 162, 174);
    private static readonly Color Accent = Color.FromArgb(64, 132, 214);
    private static readonly Color Success = Color.FromArgb(108, 201, 145);

    private readonly AccountStore _accountStore;
    private readonly AccountLoginService _loginService;
    private readonly ICodexProcessManager _processManager;
    private readonly LimitMonitor _monitor;
    private readonly AppSettingsStore _settingsStore;
    private readonly TaskRouterActivity _taskRouterActivity;
    private readonly Dictionary<int, Label> _statusLabels = [];
    private readonly Dictionary<int, Label> _nameLabels = [];
    private readonly Dictionary<int, Label> _limitLabels = [];
    private readonly Dictionary<int, RoundedButton> _startButtons = [];
    private readonly Dictionary<int, RoundedButton> _loginButtons = [];
    private readonly Dictionary<int, RoundedButton> _logoutButtons = [];
    private readonly Dictionary<int, Panel> _activeIndicators = [];
    private readonly Dictionary<int, AccountCardPanel> _accountCards = [];
    private readonly CheckBox _autoSwitch = new();
    private readonly Panel _accountList = new();
    private readonly Label _activityStatus = new() { UseMnemonic = false };
    private RoundedButton _addAccountButton = null!;
    private bool _operationInProgress;
    private string? _operationDescription;

    public AccountManagerForm(
        AccountStore accountStore,
        AccountLoginService loginService,
        ICodexProcessManager processManager,
        LimitMonitor monitor,
        AppSettingsStore settingsStore,
        Icon icon,
        TaskRouterActivity? taskRouterActivity = null)
    {
        _accountStore = accountStore;
        _loginService = loginService;
        _processManager = processManager;
        _monitor = monitor;
        _settingsStore = settingsStore;
        _taskRouterActivity = taskRouterActivity ?? new TaskRouterActivity();

        Text = "Codex Konten";
        Icon = icon;
        ClientSize = new Size(1040, 790);
        MinimumSize = new Size(1060, 830);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = Color.White;
        Font = new Font("Segoe UI Variable Text", 10);

        BuildLayout();
        FormClosing += HideInsteadOfClose;
        _monitor.LimitsUpdated += (_, _) => SafeRefresh();
        _processManager.ProcessExited += (_, _) => SafeRefresh();
        _taskRouterActivity.Changed += OnTaskRouterActivityChanged;
        RefreshView();
    }

    public void ShowWindow()
    {
        RefreshView();
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        NativeTheme.ApplyDarkTitleBar(Handle, Background);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _taskRouterActivity.Changed -= OnTaskRouterActivityChanged;
        }
        base.Dispose(disposing);
    }

    public void RefreshView()
    {
        bool routerActive = _taskRouterActivity.IsActive;
        bool accountActivity = _operationInProgress || _taskRouterActivity.IsBusy;
        int[] accounts = _accountStore.AccountNumbers.ToArray();
        if (!_accountCards.Keys.Order().SequenceEqual(accounts))
        {
            RebuildAccountCards(accounts);
        }
        var limitsSnapshot = _monitor.Current;
        foreach (int account in accounts)
        {
            AccountSummary info = _accountStore.DescribeAccount(account);
            bool loggedIn = info.State == AccountLoginState.Available;
            bool hasSavedLogin = info.State != AccountLoginState.Missing;
            bool unreadable = info.State == AccountLoginState.Unreadable;
            bool active = loggedIn && _processManager.ActiveAccount == account;
            bool pending = loggedIn && _processManager.PendingAccount == account;
            _statusLabels[account].Text = unreadable
                ? "Kontodaten nicht lesbar"
                : pending
                ? "Kontowechsel läuft …"
                : active ? "Aktiv" : loggedIn ? "Angemeldet" : "Nicht angemeldet";
            _statusLabels[account].ForeColor = active || pending ? Success : Muted;
            _activeIndicators[account].Visible = active || pending;
            _accountCards[account].IsActive = active || pending;
            string displayName = info.DisplayName;
            _nameLabels[account].Text = displayName;
            _loginButtons[account].Text = hasSavedLogin ? "Neu anmelden" : "Anmelden";
            _loginButtons[account].AccessibleName = hasSavedLogin ? $"{displayName} neu anmelden" : $"{displayName} anmelden";
            _logoutButtons[account].AccessibleName = $"{displayName} abmelden";
            _loginButtons[account].Enabled = !_processManager.IsRunning && !accountActivity;
            _logoutButtons[account].Enabled = hasSavedLogin && !_processManager.IsRunning && !accountActivity;
            _startButtons[account].Text = pending ? "Wechselt …" : active ? "Codex öffnen" : "Wechseln";
            _startButtons[account].AccessibleName = pending
                ? $"{displayName}: Kontowechsel läuft"
                : active ? $"{displayName} in Codex öffnen" : $"{displayName}: In Codex zu diesem Konto wechseln";
            _startButtons[account].Enabled = loggedIn && !_processManager.IsRunning &&
                                             _processManager.PendingAccount is null && !accountActivity;

            limitsSnapshot.TryGetValue(account, out AccountLimits? limits);
            if (unreadable)
            {
                limits = null;
            }
            _limitLabels[account].Text = LimitTextFormatter.FormatSnapshot(limits, TimeZoneInfo.Local);
        }

        _addAccountButton.Enabled = !_processManager.IsRunning && !accountActivity;
        _autoSwitch.Checked = _settingsStore.IsAutoSwitchEnabled();
        _autoSwitch.Enabled = !accountActivity;
        _autoSwitch.Text = routerActive
            ? "Auto-Swap gesperrt · Auto-Aufgabe läuft"
            : accountActivity
                ? "Auto-Swap pausiert · Kontoaktion läuft"
                : "Auto-Swap: Limit 1 ≤1 % · Limit 2 0 %";

        int? pendingAccount = _processManager.PendingAccount;
        _activityStatus.Text = routerActive
            ? "Auto-Aufgabe läuft · Kontowechsel und Auto-Swap sind geschützt."
            : _operationDescription
              ?? (pendingAccount is not null
                  ? $"Wechsel zu {_accountStore.DisplayName(pendingAccount.Value)} läuft · ChatGPT wird neu gestartet."
                  : string.Empty);
        _activityStatus.Visible = _activityStatus.Text.Length > 0;
        _activityStatus.ForeColor = routerActive ? Success : Color.FromArgb(112, 170, 240);
    }

    private void BuildLayout()
    {
        var title = new Label
        {
            Text = "Codex Konten",
            Font = new Font("Segoe UI Variable Display Semib", 24),
            AutoSize = true,
            Location = new Point(30, 18)
        };
        Controls.Add(title);

        var subtitle = new Label
        {
            Text = "Konten sicher verwalten und automatisch wechseln.",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(33, 72)
        };
        Controls.Add(subtitle);

        _activityStatus.AutoSize = false;
        _activityStatus.Location = new Point(33, 92);
        _activityStatus.Size = new Size(790, 24);
        _activityStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _activityStatus.Font = new Font("Segoe UI Variable Text Semibold", 9.5f);
        _activityStatus.Visible = false;
        Controls.Add(_activityStatus);

        _addAccountButton = CreateButton("Konto hinzufügen", new Point(850, 50), new Size(160, 42), true);
        _addAccountButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _addAccountButton.Click += async (_, _) =>
        {
            int account = _accountStore.NextAccountNumber();
            await LoginAsync(account);
        };
        Controls.Add(_addAccountButton);

        _accountList.Location = new Point(28, 120);
        _accountList.Size = new Size(984, 486);
        _accountList.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _accountList.AutoScroll = true;
        _accountList.BackColor = Background;
        _accountList.Resize += (_, _) => ResizeAccountCards();
        Controls.Add(_accountList);
        RebuildAccountCards(_accountStore.AccountNumbers);

        var refresh = CreateButton("Limits prüfen", new Point(30, 612), new Size(170, 44), true);
        refresh.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        refresh.Click += async (_, _) => await RefreshLimitsAsync(refresh);
        Controls.Add(refresh);

        var hint = new Label
        {
            Text = "Alle 30 Sek.  ·  Strg + Alt + R",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(220, 625),
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom
        };
        Controls.Add(hint);

        _autoSwitch.Text = "Auto-Swap: Limit 1 ≤1 % · Limit 2 0 %";
        _autoSwitch.AutoSize = false;
        _autoSwitch.Size = new Size(310, 30);
        _autoSwitch.ForeColor = Color.White;
        _autoSwitch.Location = new Point(610, 620);
        _autoSwitch.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        _autoSwitch.CheckedChanged += (_, _) =>
        {
            bool current = _settingsStore.IsAutoSwitchEnabled();
            if (_taskRouterActivity.IsBusy)
            {
                _autoSwitch.Checked = current;
                return;
            }
            if (current == _autoSwitch.Checked) return;
            if (!_settingsStore.TrySetAutoSwitchEnabled(_autoSwitch.Checked))
            {
                _autoSwitch.Checked = _settingsStore.IsAutoSwitchEnabled();
                MessageBox.Show(this, "Auto-Swap konnte nicht gespeichert werden.", "Codex-Konten", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        Controls.Add(_autoSwitch);

        var emergency = CreateButton("Notfall AUS", new Point(840, 720), new Size(170, 44), false);
        emergency.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        emergency.BackColor = Color.FromArgb(151, 55, 61);
        emergency.Click += async (_, _) => await EmergencyStopAsync();
        Controls.Add(emergency);

        var emergencyHint = new Label
        {
            Text = "Stoppt den Kontowechsel und Auto-Swap. Konten bleiben gespeichert.",
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(30, 733),
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom
        };
        Controls.Add(emergencyHint);
    }

    private void RebuildAccountCards(IEnumerable<int> accounts)
    {
        _accountList.SuspendLayout();
        _accountList.Controls.Clear();
        _statusLabels.Clear();
        _nameLabels.Clear();
        _limitLabels.Clear();
        _startButtons.Clear();
        _loginButtons.Clear();
        _logoutButtons.Clear();
        _activeIndicators.Clear();
        _accountCards.Clear();
        int index = 0;
        foreach (int account in accounts.Order())
        {
            AccountCardPanel card = CreateAccountCard(account);
            card.Location = new Point(0, index++ * 98);
            _accountList.Controls.Add(card);
        }
        _accountList.AutoScrollMinSize = new Size(0, index * 98);
        ResizeAccountCards();
        _accountList.ResumeLayout();
    }

    private void ResizeAccountCards()
    {
        int width = Math.Max(600, _accountList.ClientSize.Width - 20);
        foreach (AccountCardPanel card in _accountCards.Values)
        {
            card.Width = width;
        }
    }

    internal static Label CreateAccountNameLabel(string displayName) => new()
    {
        Text = displayName,
        UseMnemonic = false,
        Font = new Font("Segoe UI Variable Text Semibold", 11),
        AutoSize = false,
        Location = new Point(20, 13),
        Size = new Size(170, 28)
    };

    private AccountCardPanel CreateAccountCard(int account)
    {
        var panel = new AccountCardPanel
        {
            Size = new Size(950, 86),
            BackColor = Card,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _accountCards[account] = panel;
        var indicator = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(4, 86),
            BackColor = Accent,
            Visible = false
        };
        _activeIndicators[account] = indicator;
        panel.Controls.Add(indicator);

        var name = CreateAccountNameLabel(string.Empty);
        _nameLabels[account] = name;
        panel.Controls.Add(name);

        var status = new Label
        {
            AutoSize = false,
            Location = new Point(20, 46),
            Size = new Size(200, 25),
            ForeColor = Muted
        };
        _statusLabels[account] = status;
        panel.Controls.Add(status);

        var limits = new Label
        {
            AutoSize = false,
            Location = new Point(210, 13),
            Size = new Size(390, 58),
            ForeColor = Color.FromArgb(228, 230, 229),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _limitLabels[account] = limits;
        panel.Controls.Add(limits);

        var login = CreateButton("Anmelden", new Point(620, 23), new Size(130, 40), false);
        login.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        login.Click += async (_, _) => await LoginAsync(account);
        _loginButtons[account] = login;
        panel.Controls.Add(login);

        var logout = CreateButton("Abmelden", new Point(760, 23), new Size(98, 40), false);
        logout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        logout.Click += async (_, _) => await LogoutAsync(account);
        _logoutButtons[account] = logout;
        panel.Controls.Add(logout);

        var start = CreateButton("Öffnen", new Point(868, 23), new Size(96, 40), true);
        start.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        start.Click += async (_, _) => await StartAccountAsync(account);
        _startButtons[account] = start;
        panel.Controls.Add(start);
        void ApplyLayout()
        {
            AccountCardPositions positions = AccountCardLayout.Calculate(panel.ClientSize.Width);
            limits.Location = new Point(positions.LimitX, 13);
            limits.Width = positions.LimitWidth;
            login.Left = positions.LoginX;
            logout.Left = positions.LogoutX;
            start.Left = positions.StartX;
        }
        panel.Resize += (_, _) => ApplyLayout();
        ApplyLayout();
        return panel;
    }

    private static RoundedButton CreateButton(string text, Point location, Size size, bool accent)
    {
        return new RoundedButton
        {
            Text = text,
            Location = location,
            Size = size,
            BackColor = accent ? Accent : Color.FromArgb(43, 50, 58),
            ForeColor = Color.White,
            Font = new Font("Segoe UI Variable Text Semibold", 9.5f),
            CornerRadius = 11
        };
    }

    private async Task LoginAsync(int account)
    {
        BeginOperation($"{_accountStore.DisplayName(account)} wird angemeldet …");
        try
        {
            await _loginService.LoginAsync(account, CancellationToken.None);
            await RefreshLimitsAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Anmeldung", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            EndOperation();
        }
    }

    private async Task StartAccountAsync(int account)
    {
        BeginOperation($"Wechsel zu {_accountStore.DisplayName(account)} läuft …");
        try
        {
            await _processManager.StartAsync(account, resumeLast: false, CancellationToken.None);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Konto wechseln", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            EndOperation();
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

        BeginOperation($"{_accountStore.DisplayName(account)} wird abgemeldet …");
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
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Konto abmelden", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            EndOperation();
        }
    }

    private async Task RefreshLimitsAsync(RoundedButton? sourceButton = null)
    {
        string previousText = sourceButton?.Text ?? "Limits prüfen";
        if (sourceButton is not null)
        {
            sourceButton.Enabled = false;
            sourceButton.Text = "Prüfe …";
        }
        try
        {
            await _monitor.RefreshAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Limits prüfen", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (sourceButton is not null)
            {
                sourceButton.Text = previousText;
                sourceButton.Enabled = true;
            }
            RefreshView();
        }
    }

    private async Task EmergencyStopAsync()
    {
        if (_processManager is not ISmoothSwitchControl control)
        {
            return;
        }
        if (MessageBox.Show(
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
        RefreshView();
        if (message is not null) MessageBox.Show(this, message, "Notfall AUS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void SafeRefresh()
    {
        if (IsHandleCreated)
        {
            BeginInvoke(RefreshView);
        }
    }

    private void BeginOperation(string description)
    {
        _operationInProgress = true;
        _operationDescription = description;
        RefreshView();
    }

    private void EndOperation()
    {
        _operationInProgress = false;
        _operationDescription = null;
        RefreshView();
    }

    private void OnTaskRouterActivityChanged(object? sender, EventArgs eventArgs) => SafeRefresh();

    private void HideInsteadOfClose(object? sender, FormClosingEventArgs eventArgs)
    {
        if (eventArgs.CloseReason == CloseReason.UserClosing)
        {
            eventArgs.Cancel = true;
            Hide();
        }
    }
}
