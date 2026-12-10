using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Threading;

namespace ScreenTime;

public sealed class AppController : IAppController, IDisposable
{
    private UsageStore _store;
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private readonly bool _quarantineCorruptFiles;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _iconNotifyTimer;
    private readonly SystemThemeMonitor _systemTheme;
    private readonly AppIconResolver _iconResolver;
    private readonly WellnessReminderService _wellness = new();
    internal SystemThemeMonitor SystemTheme => _systemTheme;
    private TrackingService? _tracker;
    private bool _attached;
    private string? _error;
    private string? _settingsWarning;
    private int _ticks;
    private bool _disposed;
    private bool _exiting;
    private bool _silentShutdown;
    private readonly Dictionary<string, System.Windows.Media.ImageSource?> _icons = new();
    private readonly Dictionary<string, long> _missingIcons = new(StringComparer.Ordinal);
    private string? _lastStatusSignature;
    private long _lastRuntimeStatusWriteTick;
    public event Action? Updated;
    public event Action? IconsUpdated;
    public event Action<WellnessReminderService.ReminderNotification>? ReminderTriggered;
    public event Action? ExitRequested;
    public bool IsRecordingEnabled => _settings.RecordingEnabled;
    public bool IsPaused => !_settings.RecordingEnabled || _settings.Paused;
    public bool HasError => _error != null || (_tracker?.StatusText.Contains("异常", StringComparison.Ordinal) ?? false);
    public string StatusText => _error != null ? "采集异常 · " + _error : !_settings.RecordingEnabled ? "尚未开始记录" : _tracker?.StatusText ?? "正在初始化";
    public string CurrentAppId => _tracker?.CurrentAppId ?? "";
    public string CurrentAppName => _tracker?.CurrentAppName ?? "等待开始记录";
    public string DisplayStateText => _tracker?.DisplayStateText ?? "尚未采集";
    public bool AutoStartNeedsRepair => AutoStartManager.GetState() == AutoStartManager.RegistrationState.EnabledOtherPath;
    public string? StartupNotice
    {
        get
        {
            var notices = new List<string>();
            if (!string.IsNullOrWhiteSpace(_settingsWarning)) notices.Add(_settingsWarning);
            foreach (string warning in _store.Warnings) notices.Add(warning);
            if (AutoStartNeedsRepair) notices.Add("检测到开机自启指向旧程序路径，请在设置中重新勾选“开机自启”以更新路径。");
            return notices.Count == 0 ? null : string.Join(" ", notices);
        }
    }
    public string DataDirectory => _store.DataDirectory;
    public string TimeZoneId => _store.TimeZoneId;
    public DateTime Today => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, TimeZoneId).Date;
    public bool AutoStart { get => AutoStartManager.IsEnabled; set { AutoStartManager.Set(value); Updated?.Invoke(); } }
    public bool AutoStartWidget
    {
        get => _settings.AutoStartWidget;
        set
        {
            if (_settings.AutoStartWidget == value) return;
            bool previous = _settings.AutoStartWidget;
            SaveWidgetPreference(() => _settings.AutoStartWidget = value, () => _settings.AutoStartWidget = previous);
        }
    }
    public bool IdleFilterEnabled
    {
        get => _settings.IdleFilterEnabled;
        set
        {
            if (_settings.IdleFilterEnabled == value) return;
            bool previous = _settings.IdleFilterEnabled;
            _tracker?.SetIdleFilter(value);
            _settings.IdleFilterEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.IdleFilterEnabled = previous; _tracker?.SetIdleFilter(previous); throw; }
            Updated?.Invoke();
        }
    }
    public int IdleTimeoutMinutes
    {
        get => _settings.IdleTimeoutMinutes;
        set
        {
            if (!AppSettings.IsValidIdleTimeout(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_settings.IdleTimeoutMinutes == value) return;
            int previous = _settings.IdleTimeoutMinutes;
            _tracker?.SetIdleTimeoutMinutes(value);
            _settings.IdleTimeoutMinutes = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.IdleTimeoutMinutes = previous; _tracker?.SetIdleTimeoutMinutes(previous); throw; }
            Updated?.Invoke();
        }
    }
    public bool MediaDetectionEnabled
    {
        get => _settings.MediaDetectionEnabled;
        set
        {
            if (value == _settings.MediaDetectionEnabled) return;
            bool previous = _settings.MediaDetectionEnabled;
            _tracker?.SetMediaDetection(value);
            _settings.MediaDetectionEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.MediaDetectionEnabled = previous; _tracker?.SetMediaDetection(previous); throw; }
            Updated?.Invoke();
        }
    }
    public bool GamepadDetectionEnabled
    {
        get => _settings.GamepadDetectionEnabled;
        set
        {
            if (value == _settings.GamepadDetectionEnabled) return;
            bool previous = _settings.GamepadDetectionEnabled;
            _tracker?.SetGamepadDetection(value);
            _settings.GamepadDetectionEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.GamepadDetectionEnabled = previous; _tracker?.SetGamepadDetection(previous); throw; }
            Updated?.Invoke();
        }
    }
    public bool VisibilityDetectionEnabled
    {
        get => _settings.VisibilityDetectionEnabled;
        set
        {
            if (value == _settings.VisibilityDetectionEnabled) return;
            bool previous = _settings.VisibilityDetectionEnabled;
            _tracker?.SetVisibilityDetection(value);
            _settings.VisibilityDetectionEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.VisibilityDetectionEnabled = previous; _tracker?.SetVisibilityDetection(previous); throw; }
            Updated?.Invoke();
        }
    }
    public int? GetAppIdleTimeoutMinutes(string appId) =>
        _settings.IdleTimeoutOverrides.TryGetValue(appId, out int minutes) ? minutes : null;
    public void SetAppIdleTimeoutMinutes(string appId, int? minutes)
    {
        if (string.IsNullOrWhiteSpace(appId)) throw new ArgumentException("应用标识不能为空。", nameof(appId));
        if (minutes.HasValue && !AppSettings.IsValidIdleTimeout(minutes.Value, true)) throw new ArgumentOutOfRangeException(nameof(minutes));
        int? previous = GetAppIdleTimeoutMinutes(appId);
        if (minutes == previous) return;
        _tracker?.SetAppIdleTimeoutMinutes(appId, minutes);
        void Assign(int? value)
        {
            if (value.HasValue) _settings.IdleTimeoutOverrides[appId] = value.Value;
            else _settings.IdleTimeoutOverrides.Remove(appId);
        }
        Assign(minutes);
        try { _settings.Save(_settingsPath); }
        catch { Assign(previous); _tracker?.SetAppIdleTimeoutMinutes(appId, previous); throw; }
        Updated?.Invoke();
    }
    public bool AutoRecord
    {
        get => _settings.AutoRecord;
        set
        {
            if (_settings.AutoRecord == value) return;
            var previous = _settings.AutoRecord;
            _settings.AutoRecord = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.AutoRecord = previous; throw; }
            Updated?.Invoke();
        }
    }
    public bool DarkMode
    {
        get => _settings.FollowSystemTheme ? _systemTheme.IsDark : _settings.DarkMode;
        set
        {
            if (!_settings.FollowSystemTheme && _settings.DarkMode == value) return;
            var previous = _settings.DarkMode;
            var previousFollow = _settings.FollowSystemTheme;
            _settings.DarkMode = value;
            _settings.FollowSystemTheme = false;
            try { _settings.Save(_settingsPath); }
            catch { _settings.DarkMode = previous; _settings.FollowSystemTheme = previousFollow; throw; }
            NotifyAppearanceChanged();
        }
    }
    public bool FollowSystemTheme
    {
        get => _settings.FollowSystemTheme;
        set
        {
            if (_settings.FollowSystemTheme == value) return;
            bool previous = _settings.FollowSystemTheme;
            _settings.FollowSystemTheme = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.FollowSystemTheme = previous; throw; }
            NotifyAppearanceChanged();
        }
    }
    private void SystemAppearanceChanged()
    { if (_settings.FollowSystemTheme) NotifyAppearanceChanged(); }
    private void NotifyAppearanceChanged()
    {
        // Includes an already open app-details dialog; no new views are created.
        if (System.Windows.Application.Current != null)
            foreach (System.Windows.Window window in System.Windows.Application.Current.Windows)
                ThemeManager.Apply(window, DarkMode);
        Updated?.Invoke();
    }
    public bool AlwaysOnTop
    {
        get => _settings.AlwaysOnTop;
        set
        {
            if (_settings.AlwaysOnTop == value) return;
            var previous = _settings.AlwaysOnTop;
            _settings.AlwaysOnTop = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.AlwaysOnTop = previous; throw; }
            Updated?.Invoke();
        }
    }

    public bool PointerGlowEnabled
    {
        get => _settings.PointerGlowEnabled;
        set
        {
            if (_settings.PointerGlowEnabled == value) return;
            var previous = _settings.PointerGlowEnabled;
            _settings.PointerGlowEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.PointerGlowEnabled = previous; throw; }
            Updated?.Invoke();
        }
    }

    public bool WidgetEnabled
    {
        get => _settings.WidgetEnabled;
        set
        {
            if (_settings.WidgetEnabled == value) return;
            bool previous = _settings.WidgetEnabled;
            SaveWidgetPreference(() => _settings.WidgetEnabled = value, () => _settings.WidgetEnabled = previous);
        }
    }
    public bool WidgetPinned
    {
        get => _settings.WidgetPinned;
        set
        {
            if (_settings.WidgetPinned == value) return;
            bool previous = _settings.WidgetPinned;
            SaveWidgetPreference(() => _settings.WidgetPinned = value, () => _settings.WidgetPinned = previous);
        }
    }
    public bool WidgetLocked
    {
        get => _settings.WidgetLocked;
        set
        {
            if (_settings.WidgetLocked == value) return;
            bool previous = _settings.WidgetLocked;
            SaveWidgetPreference(() => _settings.WidgetLocked = value, () => _settings.WidgetLocked = previous);
        }
    }
    public double WidgetOpacity
    {
        get => _settings.WidgetOpacity;
        set
        {
            double clamped = Math.Clamp(double.IsFinite(value) ? value : 1.0, 0.5, 1.0);
            if (Math.Abs(_settings.WidgetOpacity - clamped) < 0.005) return;
            double previous = _settings.WidgetOpacity;
            SaveWidgetPreference(() => _settings.WidgetOpacity = clamped, () => _settings.WidgetOpacity = previous);
        }
    }
    public bool WidgetCompact
    {
        get => _settings.WidgetCompact;
        set
        {
            if (_settings.WidgetCompact == value) return;
            bool previous = _settings.WidgetCompact;
            SaveWidgetPreference(() => _settings.WidgetCompact = value, () => _settings.WidgetCompact = previous);
        }
    }
    public string WidgetMetric
    {
        get => _settings.WidgetMetric;
        set
        {
            if (!AppSettings.IsValidWidgetMetric(value) || _settings.WidgetMetric == value) return;
            string previous = _settings.WidgetMetric;
            SaveWidgetPreference(() => _settings.WidgetMetric = value, () => _settings.WidgetMetric = previous);
        }
    }
    public string Language
    {
        get => _settings.Language;
        set
        {
            if (!AppSettings.IsValidLanguage(value) || string.Equals(_settings.Language, value, StringComparison.OrdinalIgnoreCase)) return;
            string previous = _settings.Language;
            _settings.Language = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.Language = previous; throw; }
            LocalizationManager.SetLanguage(value);
            Updated?.Invoke();
        }
    }
    public bool BreakReminderEnabled
    {
        get => _settings.BreakReminderEnabled;
        set
        {
            if (_settings.BreakReminderEnabled == value) return;
            bool previous = _settings.BreakReminderEnabled;
            _settings.BreakReminderEnabled = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.BreakReminderEnabled = previous; throw; }
            if (!value) _wellness.ResetBreakCounter();
            Updated?.Invoke();
        }
    }
    public int BreakReminderMinutes
    {
        get => _settings.BreakReminderMinutes;
        set
        {
            if (!AppSettings.IsValidBreakReminderMinutes(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_settings.BreakReminderMinutes == value) return;
            int previous = _settings.BreakReminderMinutes;
            _settings.BreakReminderMinutes = value;
            try { _settings.Save(_settingsPath); }
            catch { _settings.BreakReminderMinutes = previous; throw; }
            Updated?.Invoke();
        }
    }
    public int? GetAppDailyLimitMinutes(string appId) =>
        !string.IsNullOrWhiteSpace(appId) && _settings.AppDailyLimitMinutes.TryGetValue(appId, out int minutes) ? minutes : null;
    public void SetAppDailyLimitMinutes(string appId, int? minutes)
    {
        if (string.IsNullOrWhiteSpace(appId)) throw new ArgumentException("应用标识不能为空。", nameof(appId));
        if (minutes.HasValue && (minutes.Value < 15 || minutes.Value > 720)) throw new ArgumentOutOfRangeException(nameof(minutes));
        int? previous = GetAppDailyLimitMinutes(appId);
        if (minutes == previous) return;
        void Assign(int? value)
        {
            if (value.HasValue) _settings.AppDailyLimitMinutes[appId] = value.Value;
            else _settings.AppDailyLimitMinutes.Remove(appId);
        }
        Assign(minutes);
        try { _settings.Save(_settingsPath); }
        catch { Assign(previous); throw; }
        Updated?.Invoke();
    }
    public string GetAppCategory(string appId, string? appName) =>
        AppCategoryCatalog.Resolve(appId, appName, _settings.AppCategoryOverrides);
    public string? GetAppCategoryOverride(string appId) =>
        !string.IsNullOrWhiteSpace(appId) && _settings.AppCategoryOverrides.TryGetValue(appId, out string? cat) ? cat : null;
    public void SetAppCategoryOverride(string appId, string? categoryId)
    {
        if (string.IsNullOrWhiteSpace(appId)) throw new ArgumentException("应用标识不能为空。", nameof(appId));
        if (categoryId != null && !AppCategoryCatalog.IsValidCategory(categoryId)) throw new ArgumentOutOfRangeException(nameof(categoryId));
        string? previous = GetAppCategoryOverride(appId);
        if (string.Equals(previous, categoryId, StringComparison.OrdinalIgnoreCase)) return;
        void Assign(string? value)
        {
            if (!string.IsNullOrEmpty(value)) _settings.AppCategoryOverrides[appId] = value;
            else _settings.AppCategoryOverrides.Remove(appId);
        }
        Assign(categoryId);
        try { _settings.Save(_settingsPath); }
        catch { Assign(previous); throw; }
        Updated?.Invoke();
    }
    public bool IsAppHidden(string appId) =>
        !string.IsNullOrWhiteSpace(appId) && _settings.HiddenAppIds.Contains(appId);
    public void SetAppHidden(string appId, bool hidden)
    {
        if (string.IsNullOrWhiteSpace(appId)) throw new ArgumentException("应用标识不能为空。", nameof(appId));
        bool wasHidden = _settings.HiddenAppIds.Contains(appId);
        if (wasHidden == hidden) return;
        if (hidden) _settings.HiddenAppIds.Add(appId);
        else _settings.HiddenAppIds.Remove(appId);
        try { _settings.Save(_settingsPath); }
        catch
        {
            if (wasHidden) _settings.HiddenAppIds.Add(appId);
            else _settings.HiddenAppIds.Remove(appId);
            throw;
        }
        Updated?.Invoke();
    }
    public int HiddenAppCount => _settings.HiddenAppIds.Count;
    public void ClearHiddenApps()
    {
        if (_settings.HiddenAppIds.Count == 0) return;
        var backup = _settings.HiddenAppIds.ToArray();
        _settings.HiddenAppIds.Clear();
        try { _settings.Save(_settingsPath); }
        catch
        {
            foreach (string id in backup) _settings.HiddenAppIds.Add(id);
            throw;
        }
        Updated?.Invoke();
    }
    public int DetailRetentionDays => _settings.DetailRetentionDays;
    public int SummaryRetentionDays => _settings.SummaryRetentionDays;
    public void SetRetentionPolicy(int detailDays, int summaryDays)
    {
        if (!AppSettings.IsValidDetailRetentionDays(detailDays)) throw new ArgumentOutOfRangeException(nameof(detailDays));
        if (!AppSettings.IsValidSummaryRetentionDays(summaryDays)) throw new ArgumentOutOfRangeException(nameof(summaryDays));
        if (summaryDays != 0 && summaryDays < detailDays) summaryDays = detailDays;
        if (_settings.DetailRetentionDays == detailDays && _settings.SummaryRetentionDays == summaryDays) return;
        int prevDetail = _settings.DetailRetentionDays, prevSummary = _settings.SummaryRetentionDays;
        _settings.DetailRetentionDays = detailDays;
        _settings.SummaryRetentionDays = summaryDays;
        try
        {
            _settings.Save(_settingsPath);
            _store.SetRetentionPolicy(detailDays, summaryDays);
        }
        catch
        {
            _settings.DetailRetentionDays = prevDetail;
            _settings.SummaryRetentionDays = prevSummary;
            _store.SetRetentionPolicy(prevDetail, prevSummary);
            throw;
        }
        Updated?.Invoke();
    }
    public double? WidgetLeft => _settings.WidgetLeft;
    public double? WidgetTop => _settings.WidgetTop;
    public double? WindowWidth => _settings.WindowWidth;
    public double? WindowHeight => _settings.WindowHeight;
    public double? WindowLeft => _settings.WindowLeft;
    public double? WindowTop => _settings.WindowTop;
    public void SaveWidgetPosition(double left, double top)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top)) throw new ArgumentException("组件位置无效。");
        if (_settings.WidgetLeft.HasValue && _settings.WidgetTop.HasValue &&
            Math.Abs(_settings.WidgetLeft.Value - left) < .5 && Math.Abs(_settings.WidgetTop.Value - top) < .5) return;
        double? oldLeft = _settings.WidgetLeft, oldTop = _settings.WidgetTop;
        SaveWidgetPreference(() => { _settings.WidgetLeft = left; _settings.WidgetTop = top; },
            () => { _settings.WidgetLeft = oldLeft; _settings.WidgetTop = oldTop; });
    }
    public void SaveWindowBounds(double width, double height, double left, double top)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || !double.IsFinite(left) || !double.IsFinite(top) || width < 400 || height < 300) return;
        if (_settings.WindowWidth.HasValue && _settings.WindowHeight.HasValue && _settings.WindowLeft.HasValue && _settings.WindowTop.HasValue &&
            Math.Abs(_settings.WindowWidth.Value - width) < 1 && Math.Abs(_settings.WindowHeight.Value - height) < 1 &&
            Math.Abs(_settings.WindowLeft.Value - left) < 1 && Math.Abs(_settings.WindowTop.Value - top) < 1) return;
        double? ow = _settings.WindowWidth, oh = _settings.WindowHeight, ol = _settings.WindowLeft, ot = _settings.WindowTop;
        _settings.WindowWidth = width; _settings.WindowHeight = height; _settings.WindowLeft = left; _settings.WindowTop = top;
        try { _settings.Save(_settingsPath); }
        catch { _settings.WindowWidth = ow; _settings.WindowHeight = oh; _settings.WindowLeft = ol; _settings.WindowTop = ot; }
    }
    private void SaveWidgetPreference(Action update, Action rollback)
    {
        update();
        try { _settings.Save(_settingsPath); }
        catch { rollback(); throw; }
        Updated?.Invoke();
    }

    public AppController(string dataDirectory, bool autoStart = false, bool forceWidget = false, Func<bool>? systemThemeReader = null, bool quarantineCorruptFiles = true)
    {
        Directory.CreateDirectory(dataDirectory);
        AppLogger.Initialize(dataDirectory);
        _quarantineCorruptFiles = quarantineCorruptFiles;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _settingsPath = Path.Combine(dataDirectory, "settings.json");
        _settings = quarantineCorruptFiles
            ? AppSettings.LoadOrQuarantine(_settingsPath, out _settingsWarning)
            : AppSettings.Load(_settingsPath);
        LocalizationManager.SetLanguage(_settings.Language);
        _settings.PrepareForLaunch(autoStart, forceWidget);
        _store = new UsageStore(dataDirectory, quarantineCorruptFiles, _settings.DetailRetentionDays, _settings.SummaryRetentionDays);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
        _iconNotifyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _iconNotifyTimer.Tick += (_, _) =>
        {
            _iconNotifyTimer.Stop();
            if (!_disposed) IconsUpdated?.Invoke();
        };
        _iconResolver = new AppIconResolver(dataDirectory, OnIconResolved);
        _systemTheme = new SystemThemeMonitor(systemThemeReader);
        _systemTheme.Changed += SystemAppearanceChanged;
    }

    public void Attach()
    {
        _attached = true;
        if (_settings.RecordingEnabled) EnsureTracker();
        _settings.Save(_settingsPath);
        _timer.Start();
    }

    private void EnsureTracker()
    {
        if (_tracker != null || !_attached) return;
        _tracker = new TrackingService(_settings.IdleFilterEnabled, _settings.IdleTimeoutMinutes,
            _settings.IdleTimeoutOverrides, _settings.Paused, MediaDetectionEnabled, GamepadDetectionEnabled, VisibilityDetectionEnabled);
    }

    public void StartRecording()
    {
        _settings.RecordingEnabled = true;
        _settings.Paused = false;
        try
        {
            EnsureTracker();
            _tracker?.SetPaused(false);
            _settings.Save(_settingsPath);
            _error = null;
        }
        catch (Exception ex) { _error = ex.Message; }
        Updated?.Invoke();
    }

    public void TogglePause()
    {
        if (!_settings.RecordingEnabled) { StartRecording(); return; }
        var previous = _settings.Paused;
        try
        {
            _tracker?.SetPaused(!previous);
            DrainTracking();
            _settings.Paused = !previous;
            _settings.Save(_settingsPath);
            _store.Save();
            _error = null;
        }
        catch (Exception ex) { _error = ex.Message; }
        Updated?.Invoke();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            DrainTracking();
            _ticks++;
            if (_ticks % 30 == 0)
            {
                _tracker?.Flush();
                DrainTracking();
                _store.Save();
                if (_ticks % 3600 == 0) _store.Prune();
            }
            if (_settings.BreakReminderEnabled || _settings.AppDailyLimitMinutes.Count > 0)
            {
                bool activeNow = IsRecordingEnabled && !IsPaused && _tracker != null && !_tracker.IsIdle &&
                    StatusText.StartsWith("正在记录", StringComparison.Ordinal) ||
                    (IsRecordingEnabled && !IsPaused && StatusText.StartsWith("记录中 · ", StringComparison.Ordinal) && !StatusText.Contains("锁屏", StringComparison.Ordinal));
                DaySummary? todaySummary = _settings.AppDailyLimitMinutes.Count > 0 && _ticks % 10 == 0 ? _store.GetDay(Today) : null;
                foreach (var note in _wellness.Evaluate(1.0, activeNow, Today, _settings.BreakReminderEnabled,
                    _settings.BreakReminderMinutes, _settings.AppDailyLimitMinutes, todaySummary, LocalizationManager.IsEnglish))
                {
                    ReminderTriggered?.Invoke(note);
                }
            }
            string signature = $"{StatusText}|{CurrentAppName}|{DisplayStateText}|{IsPaused}|{HasError}|{DarkMode}";
            long nowTick = Environment.TickCount64;
            bool statusChanged = signature != _lastStatusSignature;
            bool forceStatusWrite = _error != null && statusChanged;
            if (forceStatusWrite || (statusChanged && nowTick - _lastRuntimeStatusWriteTick >= 30_000) || _ticks % 60 == 0)
            {
                _lastStatusSignature = signature;
                _lastRuntimeStatusWriteTick = nowTick;
                WriteRuntimeStatus();
            }
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            AppLogger.Error("AppController", "Tick persistence/status update failed.", ex);
        }
        if (_ticks % 5 == 0 || _error != null) Updated?.Invoke();
    }

    private void WriteRuntimeStatus()
    {
        var path = Path.Combine(DataDirectory, "runtime-status.json");
        var widget = System.Windows.Application.Current?.Windows.OfType<WidgetWindow>().FirstOrDefault();
        var snapshot = new
        {
            Version = AppSettings.CurrentVersion, ProcessId = Environment.ProcessId,
            DashboardWindows = System.Windows.Application.Current?.Windows.OfType<MainWindow>().Count(),
            FullGcCollections = GC.CollectionCount(GC.MaxGeneration),
            Runtime = Environment.Version.ToString(), UpdatedAt = DateTimeOffset.Now,
            RecordingEnabled = IsRecordingEnabled, Paused = IsPaused,
            AutoRecord = AutoRecord, AutoStartWidget, IdleFilterEnabled, IdleTimeoutMinutes, MediaDetectionEnabled, GamepadDetectionEnabled, VisibilityDetectionEnabled,
            CachedDays = _store.CachedDayCount, CachedIcons = _icons.Count,
            CachedVisibilityDays = _store.CachedVisibilityDays,
            AppIdleRuleCount = _settings.IdleTimeoutOverrides.Count,
            SamplerThreadId = _tracker?.SamplerThreadId, SamplerTicks = _tracker?.SampleCount,
            SamplerPendingSegments = _tracker?.PendingSegments,
            InputIdleSeconds = _tracker?.InputIdleSeconds, IsIdle = _tracker?.IsIdle,
            DarkMode = DarkMode, FollowSystemTheme, SystemDarkMode = _systemTheme.IsDark, AlwaysOnTop = AlwaysOnTop,
            WidgetEnabled, WidgetPinned, WidgetLocked, WidgetLeft, WidgetTop,
            WidgetVisible = widget?.IsVisible,
            WidgetIsActive = widget?.IsActive,
            WidgetTopmost = widget?.Topmost,
            WidgetShowInTaskbar = widget?.ShowInTaskbar,
            WidgetDesktopAttached = widget != null && DesktopWidgetHost.IsAttached(widget),
            WidgetMode = widget?.ModeName,
            WidgetModeDetail = widget?.ModeDetail,
            WidgetScreenPosition = widget == null ? null : new { DesktopWidgetHost.GetScreenPosition(widget).Left, DesktopWidgetHost.GetScreenPosition(widget).Top },
            WindowTopmost = System.Windows.Application.Current?.MainWindow?.Topmost,
            WindowWidth = System.Windows.Application.Current?.MainWindow?.ActualWidth,
            WindowHeight = System.Windows.Application.Current?.MainWindow?.ActualHeight,
            Status = StatusText, Display = DisplayStateText,
            CurrentApp = CurrentAppName, Native = _tracker?.DiagnosticText,
            TimeZone = TimeZoneId
        };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions { WriteIndented = true });
        AtomicFile.WriteAllBytes(path, bytes, writeThrough: false, maxAttempts: 2);
    }

    public void Refresh()
    {
        try { FlushRequired(); _error = null; }
        catch (Exception ex) { _error = ex.Message; }
        Updated?.Invoke();
    }
    public DaySummary GetDay(DateTime date) => _store.GetDay(date);
    public List<DaySummary> GetWeek(DateTime end) => _store.GetWeek(end);
    public List<DaySummary> GetRange(DateTime start, DateTime end) => _store.GetRange(start, end);
    public System.Windows.Media.ImageSource? GetAppIcon(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        if (_icons.TryGetValue(appId, out var cached)) return cached;
        long nowTick = Environment.TickCount64;
        if (_missingIcons.TryGetValue(appId, out long missedAt) && nowTick - missedAt < 60_000) return null;

        // Enqueue background icon extraction (disk PNG cache -> UWP shell icon -> Win32 exe icon)
        // so UI rendering never blocks on file or shell I/O.
        var (path, aumid) = _tracker?.GetApplicationMetadata(appId) ?? (null, null);
        if (path == null && appId == "system-desktop")
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        _iconResolver.Enqueue(appId, path, aumid);
        return null;
    }

    private void OnIconResolved(string appId, System.Windows.Media.ImageSource? source)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            if (source != null)
            {
                _missingIcons.Remove(appId);
                if (_icons.Count >= 64) _icons.Remove(_icons.Keys.First());
                _icons[appId] = source;
                if (!_iconNotifyTimer.IsEnabled) _iconNotifyTimer.Start();
            }
            else
            {
                if (_missingIcons.Count >= 128) _missingIcons.Clear();
                _missingIcons[appId] = Environment.TickCount64;
            }
        }), DispatcherPriority.Background);
    }

    public void TrimViewCaches()
    {
        _store.TrimCache(1);
        _icons.Clear();
        _missingIcons.Clear();
    }
    private void ClearIconCache()
    {
        _icons.Clear();
        _missingIcons.Clear();
        _iconResolver.ClearDiskCache();
    }
    public void ExportCsv(string path, DateTime from, DateTime to)
    {
        FlushRequired();
        _store.ExportCsv(path, from, to);
    }
    public void ExportDiagnostics(string zipPath)
    {
        try { WriteRuntimeStatus(); } catch (Exception ex) { AppLogger.Warn("Diagnostics", "Status snapshot refresh failed before export.", ex); }
        AppLogger.ExportDiagnosticsZip(DataDirectory, zipPath);
    }
    public DataBackupService.BackupResult CreateBackup(string zipPath)
    {
        FlushRequired();
        _settings.Save(_settingsPath);
        return DataBackupService.CreateBackupZip(DataDirectory, zipPath);
    }
    public DataBackupService.RestoreResult RestoreBackup(string zipPath)
    {
        FlushRequired();
        var result = DataBackupService.RestoreBackupZip(zipPath, DataDirectory);
        _store = new UsageStore(DataDirectory, _quarantineCorruptFiles, _settings.DetailRetentionDays, _settings.SummaryRetentionDays);
        Updated?.Invoke();
        return result;
    }
    private void DrainTracking() { _tracker?.DrainSegments(_store.Add); _tracker?.DrainVisible(_store.AddVisible); }
    private void FlushRequired() { _tracker?.Flush(); DrainTracking(); _store.Save(); }
    public void DeleteRange(DateTime start, DateTime end)
    {
        FlushRequired();
        _store.DeleteRange(start, end);
        ClearIconCache();
        WriteRuntimeStatus();
        Updated?.Invoke();
    }
    public void DeleteAll()
    {
        FlushRequired();
        _store.DeleteAll();
        ClearIconCache();
        WriteRuntimeStatus();
        Updated?.Invoke();
    }
    public void OpenDataDirectory() => Process.Start(new ProcessStartInfo(DataDirectory) { UseShellExecute = true });
    public void Exit()
    {
        if (_exiting) return;
        try { FlushRequired(); _settings.Save(_settingsPath); }
        catch (Exception ex)
        {
            var owner = System.Windows.Application.Current?.MainWindow;
            bool proceed = ThemedDialog.Confirm(owner, LocalizationManager.Get("App_Name"),
                "最后一段记录保存失败：\n" + ex.Message + "\n\n仍然退出？",
                confirmText: "仍然退出", cancelText: "取消", danger: true);
            if (!proceed) return;
        }
        _exiting = true;
        Dispose();
        ExitRequested?.Invoke();
    }
    public void ShutdownSilently()
    {
        _silentShutdown = true;
        _exiting = true;
        AppLogger.Info("AppController", "Silent shutdown started.");
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _iconNotifyTimer.Stop();
        _systemTheme.Changed -= SystemAppearanceChanged;
        _systemTheme.Dispose();
        _iconResolver.Dispose();
        Exception? failure = null;
        try { _tracker?.Dispose(); }
        catch (Exception ex) { failure = ex; }
        try { DrainTracking(); _store.Save(); _settings.Save(_settingsPath); }
        catch (Exception ex) { failure ??= ex; }
        if (failure != null)
        {
            _error = failure.Message;
            AppLogger.Error("AppController", "Failed to save final records on dispose.", failure);
            if (!_silentShutdown && System.Windows.Application.Current != null)
                ThemedDialog.ShowWarning(System.Windows.Application.Current.MainWindow, "保存未完成",
                    "退出时未能保存最后一段记录：\n" + failure.Message + "\n\n此前保存的数据仍在 data 文件夹中。");
        }
    }
}
