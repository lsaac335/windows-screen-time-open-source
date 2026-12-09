using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ScreenTime;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _activationWait;
    private AppController? _controller;
    private Forms.NotifyIcon? _tray;
    private TrayMenu? _trayMenu;
    private MainWindow? _window;
    private WidgetWindow? _widget;
    private TrayMenu.CommandItem? _openItem;
    private TrayMenu.CommandItem? _pauseItem;
    private TrayMenu.CommandItem? _widgetItem;
    private TrayMenu.CommandItem? _backgroundItem;
    private TrayMenu.CommandItem? _dataItem;
    private TrayMenu.CommandItem? _exitItem;
    private bool _widgetMode;
    private bool _shuttingDown;
    private bool _quietWidgetStart;
    private bool _viewCleanupQueued;
    private bool _backgroundMode;
    private int _uiErrorPrompting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _quietWidgetStart = e.Args.Contains("--tray");

        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        _mutex = new Mutex(true, @"Local\ScreenTime.Local." + user, out var isNew);
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ScreenTime.Show." + user);
        if (!isNew) { _activation.Set(); Shutdown(); return; }

        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        SessionEnding += OnSessionEnding;

        try
        {
            var resolved = DataDirectoryResolver.Resolve(Arg(e.Args, "--data-dir"));
            _controller = new AppController(resolved.DirectoryPath,
                autoStart: e.Args.Contains("--tray"), forceWidget: e.Args.Contains("--widget"));
            AppLogger.Info("App", $"Startup complete (storageMode={resolved.Mode}, tray={e.Args.Contains("--tray")}, widgetArg={e.Args.Contains("--widget")})");
            // Login launch shows the widget even if the previous session used the
            // main panel. Reuse the normal reveal path to keep it visible/recoverable.
            if (_controller.WidgetEnabled) _quietWidgetStart = false;
            _controller.Attach();
            _controller.ExitRequested += () => { _shuttingDown = true; _widget?.PrepareForExit(); _window?.PrepareForExit(); Shutdown(); };
            SetupTray();
            _controller.Updated += UpdateWidgetMode;
            _controller.ReminderTriggered += ShowReminderBalloon;
            LocalizationManager.LanguageChanged += UpdateTray;
            _activationWait = ThreadPool.RegisterWaitForSingleObject(_activation, (_, _) => Dispatcher.BeginInvoke(new Action(() => ShowPanel())), null, Timeout.Infinite, false);
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            if (_controller.WidgetEnabled) UpdateWidgetMode();
            else if (!e.Args.Contains("--tray")) ShowPanel();
            _quietWidgetStart = false;
        }
        catch (Exception ex)
        {
            AppLogger.Error("App", "Fatal error during application startup.", ex);
            MessageBox.Show("屏幕时间未能启动：\n" + ex.Message + "\n\n请保留 data 目录中的文件，再检查存储位置和权限。", "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
    {
        AppLogger.Error("Dispatcher", "Unhandled UI thread exception.", args.Exception);
        args.Handled = true;
        if (_shuttingDown) return;
        if (Interlocked.Exchange(ref _uiErrorPrompting, 1) != 0) return;
        try
        {
            ThemedDialog.ShowWarning(MainWindow, LocalizationManager.Get("App_Name"),
                "操作未完成：\n" + args.Exception.Message + "\n\n错误详情已写入本地诊断日志，已有记录不会被自动删除。");
        }
        finally
        {
            Interlocked.Exchange(ref _uiErrorPrompting, 0);
        }
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        var ex = args.ExceptionObject as Exception;
        AppLogger.Error("AppDomain", $"Unhandled fatal exception (isTerminating={args.IsTerminating}).", ex);
        try { _controller?.ShutdownSilently(); } catch { }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        AppLogger.Error("TaskScheduler", "Unobserved task exception.", args.Exception);
        args.SetObserved();
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        AppLogger.Info("App", $"Windows session ending (reason={e.ReasonSessionEnding}); flushing records silently.");
        _shuttingDown = true;
        try
        {
            _widget?.PrepareForExit();
            _window?.PrepareForExit();
            _controller?.ShutdownSilently();
        }
        catch (Exception ex)
        {
            AppLogger.Error("App", "Error during silent session-ending flush.", ex);
        }
    }
    private static string? Arg(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
    private void SetupTray()
    {
        if (_controller == null) return;
        var menu = new TrayMenu(() => _controller.DarkMode);
        _trayMenu = menu;
        _openItem = menu.AddCommand(LocalizationManager.Get("Tray_Open"), "\uE8A7", (_, _) => ShowPanel());
        _widgetItem = menu.AddCommand(LocalizationManager.Get("Tray_Widget"), "\uE8A9", (_, _) =>
        {
            try { RevealWidget(); }
            catch (Exception ex) { ThemedDialog.ShowWarning(MainWindow, LocalizationManager.Get("App_Name"), "组件设置未保存：" + ex.Message); }
        });
        _backgroundItem = menu.AddCommand(LocalizationManager.Get("Tray_Background"), "\uE921", (_, _) => RunInBackground());
        _pauseItem = menu.AddCommand(LocalizationManager.Get("Tray_Start"), "\uE768", (_, _) => _controller.TogglePause());
        menu.Items.Add(new Forms.ToolStripSeparator());
        _dataItem = menu.AddCommand(LocalizationManager.Get("Tray_OpenData"), "\uE8B7", (_, _) => _controller.OpenDataDirectory());
        _exitItem = menu.AddCommand(LocalizationManager.Get("Tray_Exit"), "\uE8BB", (_, _) => _controller.Exit());
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "ScreenTime.exe") ?? System.Drawing.SystemIcons.Application;
        _tray = new Forms.NotifyIcon { Icon = icon, Text = LocalizationManager.Get("App_Name"), Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => ShowPanel();
        _controller.Updated += UpdateTray;
        UpdateTray();
    }
    private void ShowReminderBalloon(WellnessReminderService.ReminderNotification notification)
    {
        if (_shuttingDown || _tray == null) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_shuttingDown || _tray == null) return;
            try
            {
                _tray.ShowBalloonTip(5000, notification.Title, notification.Message, Forms.ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Tray", "Failed to show wellness reminder balloon.", ex);
            }
        }));
    }
    private void UpdateTray()
    {
        if (_controller == null || _tray == null || _pauseItem == null) return;
        var text = LocalizationManager.Get("App_Name") + " · " + _controller.StatusText;
        _tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        var recording = _controller.IsRecordingEnabled && !_controller.IsPaused;
        if (_openItem != null) _openItem.Text = LocalizationManager.Get("Tray_Open");
        if (_widgetItem != null) { _widgetItem.Text = LocalizationManager.Get("Tray_Widget"); _widgetItem.Checked = _controller.WidgetEnabled; }
        if (_backgroundItem != null) _backgroundItem.Text = LocalizationManager.Get("Tray_Background");
        if (_dataItem != null) _dataItem.Text = LocalizationManager.Get("Tray_OpenData");
        if (_exitItem != null) _exitItem.Text = LocalizationManager.Get("Tray_Exit");
        _pauseItem.Text = recording ? LocalizationManager.Get("Tray_Pause") : _controller.IsRecordingEnabled ? LocalizationManager.Get("Tray_Resume") : LocalizationManager.Get("Tray_Start");
        _pauseItem.Glyph = recording ? "\uE769" : "\uE768";
    }
    private void UpdateWidgetMode()
    {
        if (_shuttingDown || _backgroundMode || _controller == null) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(UpdateWidgetMode)); return; }
        bool enabled = _controller.WidgetEnabled;
        if (_widgetMode == enabled) return;
        _widgetMode = enabled;
        if (enabled)
        {
            EnsureWidget();
            _widget?.ShowWidget(reveal: !_quietWidgetStart);
            ReleasePanel();
        }
        else
        {
            _widget?.Hide();
            ShowPanel();
        }
    }
    private void RevealWidget()
    {
        if (_shuttingDown || _controller == null) return;
        _backgroundMode = false;
        _controller.WidgetEnabled = true;
        EnsureWidget();
        _widget?.ShowWidget(reveal: true);
        if (_widget?.IsVisible == true) ReleasePanel();
    }
    private void EnsureWidget()
    {
        if (_widget != null || _controller == null) return;
        var widget = new WidgetWindow(_controller);
        _widget = widget;
        widget.OpenDashboardRequested += () => ShowPanel(true);
        widget.BackgroundRequested += RunInBackground;
        widget.Closed += (_, _) =>
        {
            if (ReferenceEquals(_widget, widget)) _widget = null;
            if (ReferenceEquals(MainWindow, widget)) MainWindow = _window;
            // Sampling owns its own HWND, so recreating the component never stops recording.
            if (!_shuttingDown && !_backgroundMode && _controller.WidgetEnabled)
                Dispatcher.BeginInvoke(new Action(() => { if (_shuttingDown || _backgroundMode || !_controller.WidgetEnabled) return; EnsureWidget(); _widget?.ShowWidget(); }));
        };
    }
    private void ShowPanel(bool dashboard = false)
    {
        if (_shuttingDown || _controller == null) return;
        _backgroundMode = false;
        if (_window == null)
        {
            var panel = new MainWindow(_controller);
            _window = panel;
            MainWindow = panel;
            panel.WidgetRequested += RevealWidget;
            panel.BackgroundRequested += RunInBackground;
            panel.Closed += (_, _) =>
            {
                panel.WidgetRequested -= RevealWidget;
                panel.BackgroundRequested -= RunInBackground;
                if (ReferenceEquals(_window, panel)) _window = null;
                if (ReferenceEquals(MainWindow, panel)) MainWindow = _widget;
                _controller.TrimViewCaches();
                QueueViewCleanup();
            };
        }
        if (dashboard) _window.ShowDashboard();
        else _window.ShowAndActivate();
    }
    private void ReleasePanel()
    {
        _window?.Close();
    }
    private void RunInBackground()
    {
        if (_shuttingDown) return;
        _backgroundMode = true;
        _widget?.PrepareForExit();
        _widget?.Close();
        ReleasePanel();
        _controller?.TrimViewCaches();
        QueueViewCleanup();
    }
    private void QueueViewCleanup()
    {
        if (_viewCleanupQueued || _shuttingDown) return;
        _viewCleanupQueued = true;
        // Wait until close handlers release their local view references. This is a
        // user-triggered transition, not a periodic collection or working-set trim.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _viewCleanupQueued = false;
            if (!_shuttingDown && _window == null)
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        SessionEnding -= OnSessionEnding;
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        if (_controller != null)
        {
            _controller.Updated -= UpdateWidgetMode;
            _controller.Updated -= UpdateTray;
            _controller.ReminderTriggered -= ShowReminderBalloon;
        }
        LocalizationManager.LanguageChanged -= UpdateTray;
        _controller?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _trayMenu?.Dispose();
        _activationWait?.Unregister(null);
        _activation?.Dispose();
        if (_mutex != null) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } _mutex.Dispose(); }
        base.OnExit(e);
    }
}
