using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Timers;

using WC3LanGame.Core;
using WC3LanGame.Core.Extensions;
using WC3LanGame.Core.Network;
using WC3LanGame.Core.Warcraft3;
using WC3LanGame.Core.Warcraft3.Types;

using Timer = System.Timers.Timer;

namespace WC3LanGame.App;

public partial class MainForm : Form
{
    private const string AutoVersionText = "Auto";
    private const string NoValueText = "-";
    private static readonly TimeSpan NoGameHintDelay = TimeSpan.FromSeconds(10);

    private readonly SynchronizationContext _uiContext;
    private ProxyService _proxyService;
    private CancellationTokenSource _scanCts;
    private readonly AppSettings _settings;
    private readonly LogManager _log;
    private readonly ErrorProvider _hostAddressErrorProvider;
    private ToolStripDropDownButton _themeToolStripDropDownButton;

    private readonly Timer _updateWC3RunningStatusTimer = new(3000);

    // Tray icon
    private Icon _originalTrayIcon;
    private Icon _currentStatusIcon;
    private ConnectionStatus _trayIconStatus = ConnectionStatus.Inactive;
    private ContextMenuStrip _trayContextMenu;
    private ToolStripMenuItem _trayShowHideItem;
    private ToolStripMenuItem _trayConnectItem;
    private ToolStripMenuItem _trayWC3Item;

    public MainForm()
        : this(LoadSettingsForStartup())
    {
    }

    internal MainForm(AppSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        InitializeComponent();
        _uiContext = SynchronizationContext.Current;
        InitThemeSelector();
        InitLogContextMenu();
        _log = new LogManager(logRichTextBox, lastLogStatusLabel);
        _hostAddressErrorProvider = new ErrorProvider(components) { BlinkStyle = ErrorBlinkStyle.NeverBlink };
        InitSettingsComponent();
        InitTrayIcon();
        ApplyThemeColors();
    }

    private static AppSettings LoadSettingsForStartup() => AppSettings.Load();

    /// <summary>
    /// Queues an action for the UI thread. Unlike BeginInvoke, it also works while the window handle is being recreated.
    /// </summary>
    internal void RunOnUiThread(Action action)
    {
        _uiContext.Post(_ =>
        {
            if (!IsDisposed)
                action();
        }, null);
    }

    internal void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        Activate();
    }

    private void ApplyThemeColors()
    {
        var palette = ThemePalette.Current;

        settingsPanel.BackColor = Color.Transparent;
        gameInfoPanel.BackColor = Color.Transparent;
        gameInfoTableLayoutPanel.BackColor = Color.Transparent;
        autoReconnectCheckBox.BackColor = Color.Transparent;

        hostLabel.ForeColor = palette.PrimaryText;
        scanningNetworkLabel.ForeColor = palette.PrimaryText;
        versionLabel.ForeColor = palette.PrimaryText;
        gameLabel.ForeColor = palette.PrimaryText;
        autoReconnectCheckBox.ForeColor = palette.PrimaryText;

        hostAddressTitleLabel.ForeColor = palette.SecondaryText;
        gamePortTitleLabel.ForeColor = palette.SecondaryText;
        gameTypeTitleLabel.ForeColor = palette.SecondaryText;
        gameNameTitleLabel.ForeColor = palette.SecondaryText;
        mapNameTitleLabel.ForeColor = palette.SecondaryText;
        mapSizeTitleLabel.ForeColor = palette.SecondaryText;
        playersCountTitleLabel.ForeColor = palette.SecondaryText;
        clientCountTitleLabel.ForeColor = palette.SecondaryText;

        hostAddressValueLabel.ForeColor = palette.PrimaryText;
        gamePortValueLabel.ForeColor = palette.PrimaryText;
        gameTypeValueLabel.ForeColor = palette.PrimaryText;
        gameNameValueLabel.ForeColor = palette.PrimaryText;
        mapNameValueLabel.ForeColor = palette.PrimaryText;
        mapSizeValueLabel.ForeColor = palette.PrimaryText;
        playersCountValueLabel.ForeColor = palette.PrimaryText;
        clientCountValueLabel.ForeColor = palette.PrimaryText;

        logRichTextBox.ForeColor = palette.PrimaryText;

        lastLogStatusLabel.ForeColor = palette.SecondaryText;
        showLogToolStripLabel.ForeColor = palette.SecondaryText;
        showLogToolStripLabel.LinkColor = palette.SecondaryText;
        showLogToolStripLabel.ActiveLinkColor = palette.PrimaryText;
        showLogToolStripLabel.VisitedLinkColor = palette.SecondaryText;

        _themeToolStripDropDownButton?.ForeColor = palette.SecondaryText;

        connectionStatusLabel.ForeColor = palette.InactiveStatus;
    }

    #region Controls

    private void InitThemeSelector()
    {
        _themeToolStripDropDownButton = new ToolStripDropDownButton(GetThemeButtonText(_settings.ThemeMode))
        {
            Name = "themeToolStripDropDownButton",
            AutoToolTip = false,
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            ToolTipText = "Theme"
        };

        foreach (var themeMode in Enum.GetValues<ThemeMode>())
        {
            var themeToolStripMenuItem = new ToolStripMenuItem(GetThemeModeText(themeMode))
            {
                Name = $"theme{themeMode}ToolStripMenuItem",
                Tag = themeMode,
                Checked = themeMode == _settings.ThemeMode
            };

            themeToolStripMenuItem.Click += themeToolStripMenuItem_Click;
            _themeToolStripDropDownButton.DropDownItems.Add(themeToolStripMenuItem);
        }

        var insertIndex = Math.Max(statusStrip.Items.Count - 1, 0);
        statusStrip.Items.Insert(insertIndex, _themeToolStripDropDownButton);
    }

    private void InitLogContextMenu()
    {
        ContextMenuStrip logContextMenu = new(components);
        logContextMenu.Items.Add("Copy all", null, (_, _) =>
        {
            if (logRichTextBox.TextLength > 0)
                Clipboard.SetText(logRichTextBox.Text);
        });
        logContextMenu.Items.Add("Open log file", null, (_, _) => OpenLogFile());

        logRichTextBox.ContextMenuStrip = logContextMenu;
    }

    private void OpenLogFile()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(FileLog.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            _log.Log($"Unable to open {FileLog.FilePath}: {ex.Message}", LogLevel.Warning);
        }
    }

    private void themeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (sender is not ToolStripMenuItem { Tag: ThemeMode themeMode })
            return;

        if (_settings.ThemeMode == themeMode)
            return;

        _settings.ThemeMode = themeMode;
        UpdateThemeSelectorState();
        UpdateSettingsFromControls();
        SaveSettings();
        MessageBox.Show(
            this,
            "Theme saved. Restart the app to apply it.",
            "Restart required",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void UpdateThemeSelectorState()
    {
        _themeToolStripDropDownButton.Text = GetThemeButtonText(_settings.ThemeMode);

        foreach (ToolStripItem item in _themeToolStripDropDownButton.DropDownItems)
        {
            if (item is ToolStripMenuItem { Tag: ThemeMode themeMode } themeToolStripMenuItem)
                themeToolStripMenuItem.Checked = themeMode == _settings.ThemeMode;
        }
    }

    private static string GetThemeButtonText(ThemeMode themeMode)
    {
        return $"Theme: {GetThemeModeText(themeMode)}";
    }

    private static string GetThemeModeText(ThemeMode themeMode)
    {
        return themeMode switch
        {
            ThemeMode.Light => "Light",
            ThemeMode.Dark => "Dark",
            _ => "System"
        };
    }

    private void InitSettingsComponent()
    {
        wc3VersionComboBox.Format += (_, e) =>
        {
            e.Value = e.ListItem is WarcraftVersion v
                ? $" {v.Version()}"
                : $" {e.ListItem}";
        };

        gameTypeComboBox.Format += (_, e) =>
        {
            if (e.ListItem is WarcraftType t)
                e.Value = t.Description();
        };

        wc3VersionComboBox.Items.Add(AutoVersionText);
        foreach (var version in Enum.GetValues<WarcraftVersion>())
            wc3VersionComboBox.Items.Add(version);

        wc3VersionComboBox.SelectedItem = _settings.Version is { } savedVersion ? savedVersion : AutoVersionText;

        foreach (var gameType in Enum.GetValues<WarcraftType>())
            gameTypeComboBox.Items.Add(gameType);

        // Restore saved game type, fall back to last item (TheFrozenThrone)
        if (_settings.GameType is { } savedGameType)
            gameTypeComboBox.SelectedItem = savedGameType;
        else
            gameTypeComboBox.SelectedIndex = gameTypeComboBox.Items.Count - 1;

        // Restore saved host address
        if (!string.IsNullOrWhiteSpace(_settings.HostAddress))
            hostAddressComboBox.Text = _settings.HostAddress;

        autoReconnectCheckBox.Checked = _settings.AutoReconnect;

        // The list shows games next to the addresses, but the box itself needs only the address
        hostAddressComboBox.SelectionChangeCommitted += (_, _) =>
            RunOnUiThread(() => hostAddressComboBox.Text = GetHostAddress());
        hostAddressComboBox.TextChanged += (_, _) => UpdateConnectButtonState();
        autoReconnectCheckBox.CheckedChanged += (_, _) => StopProxyIfConnectionIsLost();
        UpdateConnectButtonState();

        UpdateWC3RunningStatus(null, null);
        _updateWC3RunningStatusTimer.Elapsed += UpdateWC3RunningStatus;
        _updateWC3RunningStatusTimer.Start();
    }

    private void InitTrayIcon()
    {
        _originalTrayIcon = (Icon)notifyIcon.Icon?.Clone();

        _trayShowHideItem = new ToolStripMenuItem("Show");
        _trayShowHideItem.Click += (_, _) => TrayMenu_ToggleWindow();

        _trayConnectItem = new ToolStripMenuItem("Connect");
        _trayConnectItem.Click += (_, _) => TrayMenu_ToggleProxy();

        _trayWC3Item = new ToolStripMenuItem("Run WC3");
        _trayWC3Item.Click += (_, _) => TrayMenu_ToggleWC3();

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Close();

        _trayContextMenu = new ContextMenuStrip();
        _trayContextMenu.Items.Add(_trayShowHideItem);
        _trayContextMenu.Items.Add(new ToolStripSeparator());
        _trayContextMenu.Items.Add(_trayConnectItem);
        _trayContextMenu.Items.Add(_trayWC3Item);
        _trayContextMenu.Items.Add(new ToolStripSeparator());
        _trayContextMenu.Items.Add(exitItem);
        _trayContextMenu.Opening += TrayContextMenu_Opening;

        notifyIcon.ContextMenuStrip = _trayContextMenu;
    }

    private void TrayContextMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
    {
        var isVisible = WindowState != FormWindowState.Minimized && Visible;
        _trayShowHideItem.Text = isVisible ? "Hide" : "Show";

        var proxyRunning = _proxyService != null;
        _trayConnectItem.Text = proxyRunning ? "Disconnect" : "Connect";
        _trayConnectItem.Enabled = proxyRunning || runProxyButton.Enabled;

        var wc3Running = WarcraftExecutable.IsWC3ProcessRunning(_settings.WarcraftExecutablePath);
        _trayWC3Item.Text = wc3Running ? "Stop WC3" : "Run WC3";
    }

    private void TrayMenu_ToggleWindow()
    {
        if (WindowState == FormWindowState.Minimized || !Visible)
            RestoreWindow();
        else
            WindowState = FormWindowState.Minimized;
    }

    private void TrayMenu_ToggleProxy()
    {
        if (_proxyService != null)
            stopProxyButton_Click(this, EventArgs.Empty);
        else
            runProxyButton_Click(this, EventArgs.Empty);
    }

    private void TrayMenu_ToggleWC3()
    {
        var wc3Running = WarcraftExecutable.IsWC3ProcessRunning(_settings.WarcraftExecutablePath);
        if (wc3Running)
            stopWC3Button_Click(this, EventArgs.Empty);
        else
            runWC3Button_Click(this, EventArgs.Empty);
    }

    private void UpdateWC3RunningStatus(object sender, ElapsedEventArgs e)
    {
        var palette = ThemePalette.Current;
        var wc3Running = WarcraftExecutable.IsWC3ProcessRunning(_settings.WarcraftExecutablePath);
        var wc3ProcessRunningStatus = wc3Running
            ? "\u25CF WC3 is running"
            : "\u25CF WC3 isn't running";
        var statusColor = wc3Running
            ? palette.StatusSuccess
            : palette.InactiveStatus;

        if (sender == null)
            UpdateControls();
        else
            RunOnUiThread(UpdateControls);

        void UpdateControls()
        {
            wc3ProcessRunningStatusLabel.Text = wc3ProcessRunningStatus;
            wc3ProcessRunningStatusLabel.ForeColor = statusColor;
            runWC3Button.Visible = !wc3Running;
            stopWC3Button.Visible = wc3Running;
        }
    }

    private async void runProxyButton_Click(object sender, EventArgs e)
    {
        var gameType = (WarcraftType)gameTypeComboBox.SelectedItem;
        HostInfo hostInfo = new(GetHostAddress(), wc3VersionComboBox.SelectedItem as WarcraftVersion?, gameType);

        await RunProxyAsync(hostInfo);
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !ConfirmPlayersDisconnect())
        {
            e.Cancel = true;
            return;
        }

        UpdateSettingsFromControls();
        SaveSettings();

        _scanCts?.Cancel();
        StopProxy();
        _updateWC3RunningStatusTimer.Stop();
        _updateWC3RunningStatusTimer.Dispose();
        _currentStatusIcon?.Dispose();
        _trayContextMenu?.Dispose();
    }

    private void SaveSettings()
    {
        if (!_settings.Save())
            _log.Log("Unable to save the settings: the file is not writable", LogLevel.Warning);
    }

    private void UpdateSettingsFromControls()
    {
        _settings.HostAddress = GetHostAddress();
        _settings.Version = wc3VersionComboBox.SelectedItem as WarcraftVersion?;
        _settings.GameType = gameTypeComboBox.SelectedItem as WarcraftType?;
        _settings.AutoReconnect = autoReconnectCheckBox.Checked;
        _settings.LogExpanded = logPanel.Visible;
    }

    private void notifyIcon_MouseDoubleClick(object sender, MouseEventArgs e)
    {
        RestoreWindow();
    }

    private void Notify(string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        notifyIcon.ShowBalloonTip(2000, "WC3 Proxy", text, icon);
    }

    private void stopProxyButton_Click(object sender, EventArgs e)
    {
        if (ConfirmPlayersDisconnect())
            StopProxy();
    }

    /// <returns>true if nobody is playing through the proxy or the user agrees to interrupt the game</returns>
    private bool ConfirmPlayersDisconnect()
    {
        if (_proxyService is not { ConnectionCount: > 0 })
            return true;

        return MessageBox.Show(
            this,
            "Warcraft III is connected through this app. If you continue, the player will drop out of the game.\n\nDisconnect?",
            "Game in progress",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private void runWC3Button_Click(object sender, EventArgs e)
    {
        var warcraftType = gameTypeComboBox.SelectedItem as WarcraftType?;
        var executablePath = WarcraftExecutable.ResolveExecutablePath(
            _settings.WarcraftExecutablePath,
            warcraftType);

        if (executablePath == null)
        {
            if (!ChooseWarcraftExecutable())
            {
                _log.Log("Warcraft III executable was not selected.", LogLevel.Warning);
                return;
            }

            executablePath = _settings.WarcraftExecutablePath;
        }

        var message = WarcraftExecutable.RunWC3(executablePath);
        _log.Log(message);
        Notify(message);
    }

    private async void stopWC3Button_Click(object sender, EventArgs e)
    {
        stopWC3Button.Enabled = false;
        var (isStopped, message) = await WarcraftExecutable.StopWC3Async(_settings.WarcraftExecutablePath);
        if (IsDisposed)
            return;

        stopWC3Button.Enabled = true;
        _log.Log(message, isStopped ? LogLevel.Info : LogLevel.Warning);
        Notify(message, isStopped ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    private void chooseWC3Button_Click(object sender, EventArgs e)
    {
        if (ChooseWarcraftExecutable())
            _log.Log($"Warcraft III executable: {_settings.WarcraftExecutablePath}");
    }

    private bool ChooseWarcraftExecutable()
    {
        var executablePath = PromptForWarcraftExecutable();
        if (executablePath == null)
            return false;

        _settings.WarcraftExecutablePath = executablePath;
        SaveSettings();
        return true;
    }

    private async void MainForm_Load(object sender, EventArgs e)
    {
        if (_settings.LogExpanded)
            SetLogExpanded(true);

        await ScanNetworkAsync();
    }

    private async Task ScanNetworkAsync()
    {
        using CancellationTokenSource scanCts = new();
        _scanCts = scanCts;

        scanningNetworkLabel.Visible = true;
        scanningNetworkProgressBar.Visible = true;
        scanningNetworkProgressBar.Minimum = 0;
        scanningNetworkProgressBar.Maximum = 1000;
        scanningNetworkProgressBar.Value = 0;
        UpdateScanButtonState();

        var progress = new Progress<double>(fraction =>
        {
            if (!IsDisposed)
                scanningNetworkProgressBar.Value = (int)(fraction * 1000);
        });

        try
        {
            var hosts = await NetworkScanner.FindHostsAsync(progress, scanCts.Token);
            if (!IsDisposed)
                ShowScannedHosts(hosts);
        }
        catch (Exception ex) when (ex is NetworkInformationException or SocketException)
        {
            _log.Log($"Unable to scan the network: {ex.Message}", LogLevel.Warning);
        }
        finally
        {
            _scanCts = null;

            if (!IsDisposed)
            {
                scanningNetworkProgressBar.Visible = false;
                scanningNetworkLabel.Visible = false;
                UpdateScanButtonState();
            }
        }
    }

    private void ShowScannedHosts(IReadOnlyList<DiscoveredHost> hosts)
    {
        // Preserve current text, replace dropdown items
        var currentText = GetHostAddress();
        var items = hosts.Select(HostListItem.Create).ToArray();
        hostAddressComboBox.Items.Clear();
        hostAddressComboBox.Items.AddRange(items);

        var games = hosts.Where(host => host.Game != null).ToList();
        hostAddressComboBox.Text = currentText.Length == 0 && games.Count == 1
            ? games[0].Address.ToString()
            : currentText;

        foreach (var game in games)
            _log.Log($"Found game at {game.Address}: {game.Game.Name}, {game.Game.MapName}, {game.Game.VersionName}", LogLevel.Success);

        _log.Log($"Network scan complete, found {hosts.Count} active hosts, {games.Count} with a game");
    }

    private void UpdateScanButtonState()
    {
        rescanButton.Enabled = _scanCts == null && _proxyService == null;
    }

    // The text of a selected list item also contains the game name
    private string GetHostAddress()
    {
        var text = hostAddressComboBox.Text.Trim();
        var item = hostAddressComboBox.Items.OfType<HostListItem>().FirstOrDefault(item => item.Caption == text);

        return item?.Address ?? text;
    }

    private async void rescanButton_Click(object sender, EventArgs e)
    {
        await ScanNetworkAsync();
    }

    private void showLogToolStripLabel_Click(object sender, EventArgs e)
    {
        SetLogExpanded(!logPanel.Visible);
    }

    private void SetLogExpanded(bool expanded)
    {
        logPanel.Visible = expanded;
        var contentBottom = expanded ? logPanel.Bottom : settingsPanel.Bottom;
        var padding = logPanel.Left;
        ClientSize = new Size(ClientSize.Width, contentBottom + padding + statusStrip.Height);
        showLogToolStripLabel.Text = expanded ? "Hide Log \u25B2" : "Show Log \u25BC";
    }

    private void MainForm_Resize(object sender, EventArgs e)
    {
        ShowInTaskbar = WindowState != FormWindowState.Minimized;
    }

    private void UpdateConnectButtonState()
    {
        var text = GetHostAddress();
        var valid = IPAddress.TryParse(text, out var address)
            ? address.AddressFamily == AddressFamily.InterNetwork
            : Uri.CheckHostName(text) == UriHostNameType.Dns;

        runProxyButton.Enabled = valid && _proxyService == null;

        if (string.IsNullOrWhiteSpace(text))
            _hostAddressErrorProvider.SetError(hostAddressComboBox, "");
        else if (!valid)
            _hostAddressErrorProvider.SetError(hostAddressComboBox, "Enter a valid IPv4 address or hostname");
        else
            _hostAddressErrorProvider.SetError(hostAddressComboBox, "");
    }

    private string PromptForWarcraftExecutable()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Select Warcraft III executable",
            Filter = "Warcraft III executables|Warcraft III.exe;Frozen Throne.exe;war3.exe|Executable files (*.exe)|*.exe|All files (*.*)|*.*",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false,
            RestoreDirectory = true,
            FileName = "Warcraft III.exe"
        };

        return dialog.ShowDialog(this) != DialogResult.OK
            ? null
            : dialog.FileName;
    }

    #endregion


    #region Logic

    private enum ConnectionStatus { Inactive, Attention, Success }

    private void UpdateConnectionStatus(string text, ConnectionStatus status)
    {
        var palette = ThemePalette.Current;
        connectionStatusLabel.Text = text;
        connectionStatusLabel.ForeColor = status switch
        {
            ConnectionStatus.Success => palette.StatusSuccess,
            ConnectionStatus.Attention => palette.StatusAttention,
            _ => palette.InactiveStatus
        };

        UpdateTrayIconStatus(status);
    }

    /// <summary>
    /// Shows the current state of the running proxy: status, number of players and tray text.
    /// </summary>
    private void UpdateProxyStatus()
    {
        var game = _proxyService.CurrentGame;
        var connectionCount = _proxyService.ConnectionCount;
        clientCountValueLabel.Text = connectionCount.ToString();

        string trayText;
        if (!_proxyService.IsNetworkAvailable)
        {
            UpdateConnectionStatus("\u25CF Network unavailable, retrying...", ConnectionStatus.Attention);
            trayText = "Network unavailable";
        }
        else if (game != null)
        {
            var latency = _proxyService.LatencyMs;
            var latencyText = latency >= 0 ? $" ({latency} ms)" : "";
            UpdateConnectionStatus($"\u25CF Game found{latencyText}", ConnectionStatus.Success);
            trayText = game.Name + (connectionCount > 0 ? $" ({connectionCount})" : "");
        }
        else if (connectionCount > 0)
        {
            // The host closes the lobby when the match starts, the players stay connected
            UpdateConnectionStatus("\u25CF In game", ConnectionStatus.Success);
            trayText = $"In game ({connectionCount})";
        }
        else
        {
            UpdateConnectionStatus("\u25CF Searching for game...", ConnectionStatus.Attention);
            trayText = "Searching...";
        }

        SetTrayText($"WC3 Proxy \u2014 {trayText}");
    }

    private void SetTrayText(string text)
    {
        // NotifyIcon.Text has a 63 characters limit
        notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private async Task RunProxyAsync(HostInfo hostInfo)
    {
        var proxyService = new ProxyService();
        SubscribeToProxyEvents(proxyService);
        _proxyService = proxyService;

        runProxyButton.Text = "Connecting...";
        SetSettingsEnabled(false);

        try
        {
            await proxyService.StartAsync(hostInfo);
        }
        catch (OperationCanceledException)
        {
            // The user disconnected or closed the window while the host name was being resolved
            return;
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException)
        {
            proxyService.Dispose();
            _proxyService = null;
            ResetUIToDisconnected();
            _log.Log($"Unable to connect: {ex.Message}", LogLevel.Error);
            MessageBox.Show(this, ex.Message, "Unable to connect", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        ClearGameInfo();
        ShowHostAddress(hostInfo.Hostname);
        _log.Log($"Proxy started, looking for a game at {hostAddressValueLabel.Text}", LogLevel.Success);

        runProxyButton.Visible = false;
        stopProxyButton.Visible = true;
        gameInfoTableLayoutPanel.Visible = true;
        UpdateProxyStatus();

        _ = ShowNoGameHintAsync(proxyService, hostInfo);
    }

    // The services raise events on background threads, and an event may arrive after the service was stopped
    private void SubscribeToProxyEvents(ProxyService proxyService)
    {
        proxyService.GameFound += (_, game) => Handle(() => ProxyService_GameFound(game));
        proxyService.GameUpdated += (_, game) => Handle(() => ProxyService_GameUpdated(game));
        proxyService.GameLost += (_, _) => Handle(ProxyService_GameLost);
        proxyService.NetworkLost += (_, _) => Handle(ProxyService_NetworkLost);
        proxyService.NetworkRestored += (_, _) => Handle(ProxyService_NetworkRestored);
        proxyService.HostAddressChanged += (_, _) => Handle(ProxyService_HostAddressChanged);
        proxyService.ConnectionCountChanged += (_, _) => Handle(ProxyService_ConnectionCountChanged);
        proxyService.ConnectionFailed += (_, message) => Handle(() => ProxyService_ConnectionFailed(message));
        proxyService.Notification += (_, message) => Handle(() => ProxyService_Notification(message));

        void Handle(Action action)
        {
            RunOnUiThread(() =>
            {
                if (_proxyService == proxyService)
                    action();
            });
        }
    }

    private async Task ShowNoGameHintAsync(ProxyService proxyService, HostInfo hostInfo)
    {
        await Task.Delay(NoGameHintDelay);
        if (IsDisposed || _proxyService != proxyService || proxyService.CurrentGame != null || proxyService.ConnectionCount > 0)
            return;

        var versionHint = hostInfo.Version == null
            ? ""
            : $", and that it runs version {hostInfo.Version.Value.Version()}: the Auto version finds any";
        _log.Log($"No game yet. Check that the host has opened a LAN lobby{versionHint}", LogLevel.Warning);
    }

    private void StopProxy()
    {
        if (_proxyService == null)
            return;

        _proxyService.Dispose();
        _proxyService = null;

        _log.Log("Proxy stopped");
        ResetUIToDisconnected();
    }

    private void ResetUIToDisconnected()
    {
        runProxyButton.Text = "Connect";
        runProxyButton.Visible = true;
        stopProxyButton.Visible = false;
        gameInfoTableLayoutPanel.Visible = false;
        UpdateConnectionStatus("Not connected", ConnectionStatus.Inactive);
        SetTrayText("WC3 Lan Game");
        SetSettingsEnabled(true);
    }

    private void SetSettingsEnabled(bool isEnabled)
    {
        hostAddressComboBox.Enabled = isEnabled;
        wc3VersionComboBox.Enabled = isEnabled;
        gameTypeComboBox.Enabled = isEnabled;
        UpdateConnectButtonState();
        UpdateScanButtonState();
    }

    private void ShowHostAddress(string hostname)
    {
        var address = _proxyService.HostAddress.ToString();
        hostAddressValueLabel.Text = address == hostname ? address : $"{hostname} ({address})";
    }

    private void ClearGameInfo()
    {
        gameNameValueLabel.Text = NoValueText;
        gamePortValueLabel.Text = NoValueText;
        gameTypeValueLabel.Text = NoValueText;
        mapNameValueLabel.Text = NoValueText;
        mapSizeValueLabel.Text = NoValueText;
        playersCountValueLabel.Text = NoValueText;
    }

    private void ProxyService_GameFound(GameInfo game)
    {
        _log.Log($"Game found: {game.Name}, {game.MapName}, {game.VersionName}", LogLevel.Success);
        Notify($"Game found: {game.Name}");
        WarnIfInstalledVersionDiffers(game);
    }

    // Warcraft III shows only the games of its own version
    private void WarnIfInstalledVersionDiffers(GameInfo game)
    {
        var installedVersion = WarcraftExecutable.GetInstalledWC3Version(_settings.WarcraftExecutablePath);
        var isKnownVersion = Enum.GetValues<WarcraftVersion>().Any(version => version.Version() == installedVersion);
        if (!isKnownVersion || installedVersion == game.VersionName)
            return;

        _log.Log($"The host runs Warcraft III {game.VersionName}, but this computer seems to have {installedVersion}. " +
                 "The game list shows only games of the same version", LogLevel.Warning);
    }

    private void ProxyService_GameUpdated(GameInfo game)
    {
        gamePortValueLabel.Text = game.Port.ToString();
        gameNameValueLabel.Text = game.Name;
        gameTypeValueLabel.Text = $"{game.GameType.Description()} {game.VersionName}";
        mapNameValueLabel.Text = game.MapName;
        mapSizeValueLabel.Text = $"{game.MapSizeCategory} ({game.MapWidth} x {game.MapHeight})";
        playersCountValueLabel.Text = $"{game.CurrentPlayersCount} / {game.PlayerSlotsCount} / {game.SlotsCount}";
        UpdateProxyStatus();
    }

    private void ProxyService_GameLost()
    {
        if (_proxyService.ConnectionCount > 0)
        {
            _log.Log("The host no longer announces the lobby, the match goes on");
        }
        else
        {
            _log.Log("The host no longer announces the game");
            Notify("The host no longer announces the game");
            ClearGameInfo();
        }

        UpdateProxyStatus();
    }

    private void ProxyService_NetworkLost()
    {
        _log.Log("Connection lost: the host's network is not reachable", LogLevel.Warning);
        Notify("Connection lost", ToolTipIcon.Warning);
        UpdateProxyStatus();
        StopProxyIfConnectionIsLost();
    }

    // Without auto-reconnect the proxy stops, but never while somebody is playing through it
    private void StopProxyIfConnectionIsLost()
    {
        if (_proxyService is { IsNetworkAvailable: false, ConnectionCount: 0 } && !autoReconnectCheckBox.Checked)
            StopProxy();
    }

    private void ProxyService_NetworkRestored()
    {
        _log.Log("The network is available again", LogLevel.Success);
        UpdateProxyStatus();
    }

    private void ProxyService_HostAddressChanged()
    {
        ShowHostAddress(GetHostAddress());
        _log.Log($"The host has a new address: {hostAddressValueLabel.Text}");
    }

    private void ProxyService_ConnectionCountChanged()
    {
        if (_proxyService is { ConnectionCount: 0, CurrentGame: null })
            ClearGameInfo();

        UpdateProxyStatus();
        StopProxyIfConnectionIsLost();
    }

    private void ProxyService_ConnectionFailed(string message)
    {
        _log.Log($"{message} Check the firewall and port forwarding of the host.", LogLevel.Error);
        Notify("Unable to join: the host does not accept the game connection", ToolTipIcon.Error);
    }

    private void ProxyService_Notification(string message)
    {
        _log.Log(message);
        Notify(message);
    }

    [DllImport("user32.dll", SetLastError = false)]
    private static extern bool DestroyIcon(IntPtr handle);

    private void UpdateTrayIconStatus(ConnectionStatus status)
    {
        if (_originalTrayIcon == null || status == _trayIconStatus)
            return;

        _trayIconStatus = status;

        var previousStatusIcon = _currentStatusIcon;
        _currentStatusIcon = status switch
        {
            ConnectionStatus.Success => CreateOverlayIcon(_originalTrayIcon, ThemePalette.TraySuccess),
            ConnectionStatus.Attention => CreateOverlayIcon(_originalTrayIcon, ThemePalette.TrayAttention),
            _ => null
        };
        notifyIcon.Icon = _currentStatusIcon ?? _originalTrayIcon;
        previousStatusIcon?.Dispose();
    }

    private static Icon CreateOverlayIcon(Icon baseIcon, Color dotColor)
    {
        var palette = ThemePalette.Current;
        using var bmp = baseIcon.ToBitmap();
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var dotSize = Math.Max(bmp.Width / 3, 4);
        var x = bmp.Width - dotSize - 1;
        var y = bmp.Height - dotSize - 1;

        using (var borderBrush = new SolidBrush(palette.TrayIconBorder))
            g.FillEllipse(borderBrush, x - 1, y - 1, dotSize + 2, dotSize + 2);
        using (var dotBrush = new SolidBrush(dotColor))
            g.FillEllipse(dotBrush, x, y, dotSize, dotSize);

        var hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    #endregion
}
