using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ScreenTime
{
    public partial class MainWindow : Window
    {
        private readonly IAppController _controller;
        private readonly DispatcherTimer _toastTimer;
        private DateTime _selectedDate;
        private DateTime _lastToday;
        private bool _followToday = true;
        private int _rangeDays = 1;
        private bool IsMultiDay => _rangeDays > 1;
        private bool _showRawForeground;
        private bool _showVisible;
        private bool _ready;
        private bool _rendering;
        private bool? _lastDarkMode;
        private string _lastLanguage = "";
        private string _page = "overview";
        private string _lastVisiblePage = "";
        private string _selectedCategory = "all";
        private string _liveIconAppId = "";
        private ImageSource? _liveIconSource;
        private int _appPage;
        private string _lastAppSearch = "";
        private const int AppsPerPage = 25;
        private DaySummary? _summary;
        private List<DaySummary> _rangeSummaries = new List<DaySummary>();
        private DateTime? _cachedRangeEnd;
        private int _cachedRangeDays;
        private List<DaySummary>? _cachedRangePrefix;
        private DateTime? _cachedPrevDate;
        private DaySummary? _cachedPrevDay;
        private readonly Dictionary<StackPanel, Dictionary<string, AppRowView>> _rowCaches = new Dictionary<StackPanel, Dictionary<string, AppRowView>>();
        private static readonly string[] AppColors = { "#6373F2", "#34B89A", "#E5A04B", "#4A9CE8", "#D46E9E", "#7C8AA6" };
        public event Action? WidgetRequested;
        public event Action? BackgroundRequested;

        public MainWindow(IAppController controller)
        {
            _controller = controller;
            _selectedDate = _lastToday = controller.Today;
            _toastTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.8) };
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastHost.Visibility = Visibility.Collapsed; };
            InitializeComponent();
            ConfigureNativeFrame();
            RestoreWindowBounds();
            AboutVersionText.Text = $"版本 {AppSettings.CurrentVersion} · 开源许可：MIT";
            FooterVersionText.Text = $"屏幕时间 {AppSettings.CurrentVersion} · 本地优先的 Windows 使用记录";
            AppsBarChart.AppSelected += app => ShowAppDetails(app, _selectedDate, _rangeDays);
            MainChart.BucketClicked += _ => ChartDetails_Click(this, new RoutedEventArgs());
            ThemeManager.Apply(this, _controller.DarkMode);
            RebuildCategoryFilterOptions();
            ApplyLocalization();
            DateSelector.SelectedDate = _selectedDate;
            DateSelector.DisplayDateEnd = _lastToday;
            _ready = true;
            _controller.Updated += Controller_Updated;
            _controller.IconsUpdated += Controller_IconsUpdated;
            LocalizationManager.LanguageChanged += OnLanguageChanged;
            Loaded += (_, _) => Render();
            IsVisibleChanged += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) Render(); };
            Closing += Window_Closing;
            Closed += (_, _) =>
            {
                _toastTimer.Stop();
                _controller.Updated -= Controller_Updated;
                _controller.IconsUpdated -= Controller_IconsUpdated;
                LocalizationManager.LanguageChanged -= OnLanguageChanged;
            };
            StateChanged += (_, _) => { UpdateCaptionLayout(); if (IsVisible && WindowState != WindowState.Minimized) Render(); };
            SizeChanged += (_, _) => UpdateCaptionLayout();
            LocationChanged += (_, _) => UpdateCaptionLayout();
            DpiChanged += (_, _) => UpdateCaptionLayout();
            PreviewKeyDown += MainWindow_PreviewKeyDown;
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) != 0)
            {
                if (e.Key == Key.Q) { e.Handled = true; _controller.Exit(); return; }
                if (e.Key == Key.R) { e.Handled = true; Refresh_Click(this, new RoutedEventArgs()); return; }
                if (e.Key == Key.F)
                {
                    e.Handled = true;
                    _page = "apps";
                    Render();
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    return;
                }
                if (e.Key == Key.D1) { e.Handled = true; _page = "overview"; Render(); return; }
                if (e.Key == Key.D2) { e.Handled = true; _page = "apps"; Render(); return; }
                if (e.Key == Key.D3) { e.Handled = true; _page = "settings"; Render(); return; }
            }
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                Refresh_Click(this, new RoutedEventArgs());
                return;
            }
            if ((mods & ModifierKeys.Alt) != 0)
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Left && _page != "settings") { e.Handled = true; PrevDate_Click(this, new RoutedEventArgs()); return; }
                if (key == Key.Right && _page != "settings") { e.Handled = true; NextDate_Click(this, new RoutedEventArgs()); return; }
            }
        }

        private void RestoreWindowBounds()
        {
            var areas = GetMonitorWorkingAreas();
            var targetArea = areas.Count > 0 ? areas[0] : SystemParameters.WorkArea;
            if (_controller.WindowLeft is double savedL && _controller.WindowTop is double savedT)
            {
                var probe = new Point(savedL + 40, savedT + 40);
                var matched = areas.FirstOrDefault(a => a.Contains(probe));
                if (!matched.IsEmpty) targetArea = matched;
            }

            if (_controller.WindowWidth is double savedW && _controller.WindowHeight is double savedH &&
                savedW >= MinWidth && savedH >= MinHeight)
            {
                Width = Math.Min(savedW, targetArea.Width);
                Height = Math.Min(savedH, targetArea.Height);
            }
            else
            {
                Width = Math.Min(Width, targetArea.Width);
                Height = Math.Min(Height, targetArea.Height);
            }

            if (_controller.WindowLeft is double left && _controller.WindowTop is double top &&
                areas.Any(a => a.Contains(new Point(left + 40, top + 40))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = Math.Clamp(left, targetArea.Left, Math.Max(targetArea.Left, targetArea.Right - Width));
                Top = Math.Clamp(top, targetArea.Top, Math.Max(targetArea.Top, targetArea.Bottom - Height));
            }
        }

        private List<Rect> GetMonitorWorkingAreas()
        {
            var fallbackDpi = VisualTreeHelper.GetDpi(this);
            var primary = Forms.Screen.PrimaryScreen;
            return Forms.Screen.AllScreens.OrderBy(s => s.DeviceName != primary?.DeviceName).Select(s =>
            {
                var scale = GetMonitorScale(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2, fallbackDpi);
                return new Rect(s.WorkingArea.Left / scale.X, s.WorkingArea.Top / scale.Y,
                    s.WorkingArea.Width / scale.X, s.WorkingArea.Height / scale.Y);
            }).ToList();
        }

        private static (double X, double Y) GetMonitorScale(int px, int py, DpiScale fallback)
        {
            try
            {
                var monitor = MonitorFromPoint(new WinPoint { X = px, Y = py }, 2);
                if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
                    return (dpiX / 96d, dpiY / 96d);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return (fallback.DpiScaleX, fallback.DpiScaleY);
        }

        [StructLayout(LayoutKind.Sequential)] private struct WinPoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(WinPoint pt, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        private void ShowToast(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            ToastText.Text = message;
            ToastHost.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void OnLanguageChanged()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(OnLanguageChanged)); return; }
            ApplyLocalization();
            if (IsVisible && WindowState != WindowState.Minimized) Render();
        }

        private void ApplyLocalization()
        {
            if (_lastLanguage == LocalizationManager.CurrentLanguage) return;
            _lastLanguage = LocalizationManager.CurrentLanguage;
            bool en = LocalizationManager.IsEnglish;
            Title = en ? "ScreenTime · Local Screen Usage" : "屏幕时间 · Screen Time";
            BrandTitleText.Text = LocalizationManager.Get("App_Name");
            OverviewNavText.Text = en ? "Overview" : "使用概览";
            AppsNavText.Text = LocalizationManager.Get("Nav_Apps");
            SettingsNavText.Text = LocalizationManager.Get("Nav_Settings");
            TodayButton.Content = LocalizationManager.Get("Range_Today");
            YesterdayButton.Content = LocalizationManager.Get("Range_Yesterday");
            WeekButton.Content = LocalizationManager.Get("Range_Week");
            MonthButton.Content = LocalizationManager.Get("Range_Month");
            ActiveMetricButton.Content = AppsActiveMetric.Content = LocalizationManager.Get("Metric_Active");
            ForegroundMetricButton.Content = AppsForegroundMetric.Content = LocalizationManager.Get("Metric_Foreground");
            VisibleMetricButton.Content = AppsVisibleMetric.Content = LocalizationManager.Get("Metric_Visible");
            ChartDetailsButton.Content = LocalizationManager.Get("Btn_Details");
            TopAppsTitleText.Text = en ? "Apps & Categories" : "应用与分类";
            AllAppsLinkButton.Content = LocalizationManager.Get("Btn_All");
            AppCompareTitleText.Text = LocalizationManager.Get("Card_AppCompare");
            SearchPlaceholderText.Text = LocalizationManager.Get("Search_Placeholder");
            SidebarWidgetText.Text = en ? "Desktop Widget" : "桌面小组件";
            SidebarExportText.Text = en ? "Export CSV" : "导出 CSV";
            SidebarLocalLabel.Text = en ? "Now Tracking" : "当前前台";
            SidebarWorkspaceLabel.Text = en ? "Workspace" : "工作台";
            SidebarActionsLabel.Text = en ? "Quick Actions" : "快捷操作";
            ScreenTileHeading.Text = en ? "Screen On" : "亮屏时长";
            ForegroundTileHeading.Text = en ? "Foreground" : "前台时长";
            JumpAppearanceBtn.Content = en ? "Appearance" : "外观与常驻";
            JumpTrackingBtn.Content = en ? "Tracking" : "应用计时";
            JumpWellnessBtn.Content = en ? "Wellness" : "健康提醒";
            JumpDataBtn.Content = en ? "Data & Backup" : "数据与备份";
            SettingsAppearanceHeading.Text = LocalizationManager.Get("Settings_Appearance");
            PointerGlowCheck.Content = LocalizationManager.Get("Settings_PointerGlow");
            PointerGlowHintText.Text = LocalizationManager.Get("Settings_PointerGlowHint");
            SettingsWellnessHeading.Text = LocalizationManager.Get("Settings_Wellness");
            SettingsDataHeading.Text = LocalizationManager.Get("Settings_Data");
            OpenDataButton.Content = LocalizationManager.Get("Btn_OpenData");
            ExportCsvButton.Content = LocalizationManager.Get("Btn_ExportCsv");
            BackupButton.Content = LocalizationManager.Get("Btn_Backup");
            RestoreButton.Content = LocalizationManager.Get("Btn_Restore");
            ExportDiagButton.Content = LocalizationManager.Get("Btn_ExportDiag");
            DeleteRangeButton.Content = LocalizationManager.Get("Btn_DeleteRange");
            DeleteAllButton.Content = LocalizationManager.Get("Btn_DeleteAll");
            ExitButton.Content = LocalizationManager.Get("Btn_Exit");
            AboutVersionText.Text = en
                ? $"Version {AppSettings.CurrentVersion} · MIT License"
                : $"版本 {AppSettings.CurrentVersion} · 开源许可：MIT";
            FooterVersionText.Text = en
                ? $"ScreenTime {AppSettings.CurrentVersion} · Local-first Windows screen usage tracker"
                : $"屏幕时间 {AppSettings.CurrentVersion} · 本地优先的 Windows 使用记录";
            RebuildCategoryFilterOptions();
        }

        private void RebuildCategoryFilterOptions()
        {
            bool prevReady = _ready;
            _ready = false;
            bool en = LocalizationManager.IsEnglish;
            string keep = _selectedCategory;
            CategoryFilterBox.Items.Clear();
            CategoryFilterBox.Items.Add(new ComboBoxItem { Content = LocalizationManager.Get("Category_All"), Tag = "all" });
            foreach (var cat in AppCategoryCatalog.All)
                CategoryFilterBox.Items.Add(new ComboBoxItem { Content = en ? cat.EnName : cat.ZhName, Tag = cat.Id });
            CategoryFilterBox.SelectedValue = keep;
            if (CategoryFilterBox.SelectedIndex < 0) CategoryFilterBox.SelectedIndex = 0;
            _ready = prevReady;
        }

        public void ShowAndActivate()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Render();
        }

        public void PrepareForExit() { }

        public void ShowDashboard()
        {
            _page = "overview";
            SelectDate(_controller.Today, 1);
            ShowAndActivate();
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            // Persist user's preferred window size and placement when closing normally.
            if (WindowState == WindowState.Normal && double.IsFinite(ActualWidth) && double.IsFinite(ActualHeight))
                _controller.SaveWindowBounds(ActualWidth, ActualHeight, Left, Top);
        }

        private void Controller_Updated()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Controller_Updated)); return; }
            if (IsVisible && WindowState != WindowState.Minimized) Render();
        }

        private void Controller_IconsUpdated()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Controller_IconsUpdated)); return; }
            if (!IsVisible || WindowState == WindowState.Minimized || _summary == null || _rendering) return;
            UpdateLiveAppCard(_controller.IsRecordingEnabled, _controller.IsPaused, _controller.HasError);
            if (_page == "overview") RenderTopApps(_summary.Apps);
            else if (_page == "apps") RenderAllApps(_summary.Apps);
        }

        private void Render()
        {
            if (!_ready || _rendering) return;
            _rendering = true;
            try
            {
                ThemeManager.Apply(this, _controller.DarkMode);
                PointerGlow.SetGlobalEnabled(_controller.PointerGlowEnabled);
                if (_lastDarkMode != _controller.DarkMode)
                {
                    _lastDarkMode = _controller.DarkMode;
                    _rowCaches.Clear(); TopAppsHost.Children.Clear(); AllAppsHost.Children.Clear();
                }
                Topmost = _controller.AlwaysOnTop;
                PinButton.IsChecked = _controller.AlwaysOnTop;
                PinButton.ToolTip = _controller.AlwaysOnTop ? "取消面板置顶" : "置顶面板";
                System.Windows.Automation.AutomationProperties.SetName(PinButton, _controller.AlwaysOnTop ? "取消面板置顶" : "置顶面板");
                DateTime today = _controller.Today;
                if (today != _lastToday)
                {
                    if (_followToday) _selectedDate = today;
                    _lastToday = today;
                    InvalidateWeekCache();
                }
                DateSelector.DisplayDateEnd = today;
                if (DateSelector.SelectedDate != _selectedDate) DateSelector.SelectedDate = _selectedDate;
                NextDateButton.IsEnabled = _selectedDate < today;
                bool enabled = _controller.IsRecordingEnabled;
                bool paused = _controller.IsPaused;
                string runtimeStatus = _controller.StatusText ?? "";
                bool warning = _controller.HasError || runtimeStatus.Contains("异常") || runtimeStatus.Contains("不支持");
                bool waiting = runtimeStatus.Contains("等待") || runtimeStatus.Contains("初始化") || runtimeStatus.Contains("未活动");
                bool neutral = !enabled || paused || waiting || runtimeStatus.Contains("空闲中") || runtimeStatus.Contains("休眠") || runtimeStatus.Contains("屏幕已关闭") || runtimeStatus.Contains("已停止");
                StatusLabel.Text = !enabled ? "尚未开始" : paused ? "已暂停" : _controller.HasError ? "采集异常" : string.IsNullOrEmpty(runtimeStatus) ? "等待状态" : runtimeStatus;
                var statusColor = Brush(warning ? "#C56E45" : neutral ? "#8B91A3" : "#318765");
                StatusLabel.Foreground = statusColor;
                StatusDot.Fill = statusColor;
                StatusDotHalo.Fill = statusColor;
                StatusPill.Background = Brush(warning ? "#FFF0E9" : neutral ? "#EDEFF4" : "#EAF6F0");
                StatusPill.BorderBrush = warning ? ThemeManager.GetBrush("StatusWarning") : neutral ? ThemeManager.GetBrush("Line") : ThemeManager.GetBrush("StatusGoodBorder");
                PauseButton.Content = !enabled ? "开始" : paused ? "继续" : "暂停";
                UpdateLiveAppCard(enabled, paused, warning);
                DisplayStateText.Text = _controller.DisplayStateText;
                WelcomePanel.Visibility = !enabled && _page != "settings" ? Visibility.Visible : Visibility.Collapsed;
                string? startupNotice = _controller.StartupNotice;
                ErrorBanner.Visibility = warning || !string.IsNullOrEmpty(startupNotice) ? Visibility.Visible : Visibility.Collapsed;
                ErrorText.Text = warning
                    ? runtimeStatus + "。当前受影响区间不会推算为正常使用时间。" + (string.IsNullOrEmpty(startupNotice) ? "" : " " + startupNotice)
                    : startupNotice ?? "";
                ForegroundRuleText.Text = _controller.IdleFilterEnabled
                    ? "活跃时长按键鼠操作" + (_controller.MediaDetectionEnabled ? "、媒体推测" : "") + (_controller.GamepadDetectionEnabled ? "、手柄输入" : "") + "估算；空闲阈值为 " + _controller.IdleTimeoutMinutes + " 分钟。前台时长包含空闲。"
                    : "空闲过滤已关闭：之后记录的活跃时长与前台时长相同，仍只统计获得焦点的应用。";
                PageHeading.Visibility = Visibility.Collapsed;
                PageTitle.Text = _page == "settings" ? "设置" : "应用统计";
                PageSubtitle.Text = _page == "settings" ? "记录、外观与数据管理" : RangeText();
                OverviewNav.IsChecked = _page == "overview";
                AppsNav.IsChecked = _page == "apps";
                SettingsNav.IsChecked = _page == "settings";
                OverviewPanel.Visibility = _page == "overview" ? Visibility.Visible : Visibility.Collapsed;
                AppsPanel.Visibility = _page == "apps" ? Visibility.Visible : Visibility.Collapsed;
                SettingsPanel.Visibility = _page == "settings" ? Visibility.Visible : Visibility.Collapsed;
                if (_lastVisiblePage != _page)
                {
                    _lastVisiblePage = _page;
                    UIElement activeView = _page == "apps" ? AppsPanel : _page == "settings" ? SettingsPanel : OverviewPanel;
                    PlayPageTransition(activeView);
                }
                DateToolbar.Visibility = _page == "settings" ? Visibility.Collapsed : Visibility.Visible;
                if (_page == "settings")
                {
                    AutoStartCheck.IsChecked = _controller.AutoStart;
                    AutoRecordCheck.IsChecked = _controller.AutoRecord;
                    AutoStartWidgetCheck.IsChecked = _controller.AutoStartWidget;
                    IdleFilterCheck.IsChecked = _controller.IdleFilterEnabled;
                    MediaDetectionCheck.IsChecked = _controller.MediaDetectionEnabled;
                    GamepadDetectionCheck.IsChecked = _controller.GamepadDetectionEnabled;
                    VisibilityDetectionCheck.IsChecked = _controller.VisibilityDetectionEnabled;
                    IdleTimeoutSelector.SelectedValue = _controller.IdleTimeoutMinutes.ToString(CultureInfo.InvariantCulture);
                    IdleTimeoutSelector.IsEnabled = _controller.IdleFilterEnabled;
                    IdleRuleDescription.Text = "开启后，连续 " + _controller.IdleTimeoutMinutes + " 分钟无键鼠操作的后续区间会排除；前 " + _controller.IdleTimeoutMinutes + " 分钟仍计入活跃。前台时长与亮屏时长不受影响。\n\n下方可用媒体播放和手柄输入补充活动依据。阅读仍可能被判为空闲，可在应用详情单独调整规则。修改只影响之后的记录。";
                    ThemeSelector.SelectedValue = _controller.FollowSystemTheme ? "system" : _controller.DarkMode ? "dark" : "light";
                    LanguageSelector.SelectedValue = _controller.Language;
                    PointerGlowCheck.IsChecked = _controller.PointerGlowEnabled;
                    TopmostCheck.IsChecked = _controller.AlwaysOnTop;
                    WidgetModeCheck.IsChecked = _controller.WidgetEnabled;
                    BreakReminderCheck.IsChecked = _controller.BreakReminderEnabled;
                    BreakReminderSelector.SelectedValue = _controller.BreakReminderMinutes.ToString(CultureInfo.InvariantCulture);
                    BreakReminderSelector.IsEnabled = _controller.BreakReminderEnabled;
                    int hiddenCount = _controller.HiddenAppCount;
                    HiddenAppsStatusText.Text = hiddenCount == 0
                        ? LocalizationManager.Pick("当前未隐藏任何应用；可在任意应用详情页选择隐藏，不影响原始记录。", "No hidden apps. Hide any app from its detail dialog without deleting raw data.")
                        : LocalizationManager.Pick($"当前已在榜单中隐藏 {hiddenCount} 个应用（原始数据保留）。", $"{hiddenCount} app(s) hidden from rankings (raw data preserved).");
                    ClearHiddenAppsButton.IsEnabled = hiddenCount > 0;
                    DetailRetentionSelector.SelectedValue = _controller.DetailRetentionDays.ToString(CultureInfo.InvariantCulture);
                    SummaryRetentionSelector.SelectedValue = _controller.SummaryRetentionDays.ToString(CultureInfo.InvariantCulture);
                    DataPathText.Text = _controller.DataDirectory;
                    TimeZoneText.Text = "统计时区：" + _controller.TimeZoneId + "（固定，不随系统校时重排历史）";
                    SelectedRangeText.Text = "当前选定范围：" + RangeText() + "。删除历史不会停止之后的记录。";
                    return;
                }
                ActiveMetricButton.IsChecked = AppsActiveMetric.IsChecked = !_showRawForeground && !_showVisible;
                ForegroundMetricButton.IsChecked = AppsForegroundMetric.IsChecked = _showRawForeground;
                VisibleMetricButton.IsChecked = AppsVisibleMetric.IsChecked = _showVisible;
                TodayButton.IsChecked = _rangeDays == 1 && _selectedDate == today;
                YesterdayButton.IsChecked = _rangeDays == 1 && _selectedDate == today.AddDays(-1);
                WeekButton.IsChecked = _rangeDays == 7;
                MonthButton.IsChecked = _rangeDays == 30;

                if (IsMultiDay)
                {
                    _rangeSummaries = GetRangeCached(_selectedDate, _rangeDays, today);
                    _summary = Combine(_rangeSummaries, _rangeDays);
                }
                else _summary = _controller.GetDay(_selectedDate);
                var summary = _summary;
                MetricHintText.Text = _showVisible ? "允许多应用并行累计；表示展示，不代表关注" : _showRawForeground ? "包括空闲；只计获得焦点的应用" : "扣除超出阈值的空闲，是活跃估计值";
                if (_page == "apps") { RenderAllApps(summary.Apps); return; }
                bool en = LocalizationManager.IsEnglish;
                HeroMetricHeading.Text = _rangeDays == 30 ? (en ? "30-Day Active" : "近 30 天活跃")
                    : _rangeDays == 7 ? (en ? "7-Day Active" : "近 7 天活跃")
                    : _selectedDate == today ? (en ? "Today Active" : "今日活跃")
                    : (en ? _selectedDate.ToString("MMM d Active", CultureInfo.InvariantCulture) : _selectedDate.ToString("M月d日") + "活跃");
                DurationTypography.Set(ScreenValue, summary.HasData ? FormatDuration(summary.ScreenSeconds) : "—");
                DurationTypography.Set(ForegroundValue, summary.HasData ? FormatDuration(summary.ForegroundSeconds) : "—");
                OverviewRing.SetUsage(summary.ForegroundSeconds, summary.ScreenSeconds, summary.HasData);
                UpdateTrendPill(summary);
                DurationTypography.Set(RawForegroundValue, summary.HasData ? FormatForegroundDuration(summary.RawForegroundSeconds, summary.HasLegacyActivity) : "—");
                double unlockedRatio = summary.HasData && summary.ScreenSeconds > 0
                    ? Math.Clamp((summary.ScreenSeconds - summary.LockedSeconds) / summary.ScreenSeconds, 0, 1)
                    : 0;
                ScreenBarFillCol.Width = new GridLength(unlockedRatio, GridUnitType.Star);
                ScreenBarRestCol.Width = new GridLength(Math.Max(0.001, 1.0 - unlockedRatio), GridUnitType.Star);
                LockedValue.Text = !summary.HasData ? (en ? "No data yet" : "暂无亮屏记录")
                    : summary.LockedSeconds >= 1 ? (en ? "Locked " + FormatDuration(summary.LockedSeconds) : "含锁屏 " + FormatDuration(summary.LockedSeconds))
                    : (en ? "All unlocked" : "全部为解锁亮屏");
                double activeOfFg = summary.HasData && summary.RawForegroundSeconds > 0
                    ? Math.Clamp(summary.ForegroundSeconds / summary.RawForegroundSeconds, 0, 1)
                    : 0;
                ForegroundBarFillCol.Width = new GridLength(activeOfFg, GridUnitType.Star);
                ForegroundBarRestCol.Width = new GridLength(Math.Max(0.001, 1.0 - activeOfFg), GridUnitType.Star);
                RawForegroundCaption.Text = summary.HasLegacyActivity ? (en ? "≥ legacy lower bound" : "≥ 旧记录下限")
                    : summary.HasData && summary.RawForegroundSeconds > 0
                        ? (en ? $"Incl. idle · {activeOfFg:P0} active" : $"含空闲 · 活跃比 {activeOfFg:P0}")
                        : (en ? "Includes idle" : "含空闲");
                HeroSecondarySummary.Text = _controller.IdleFilterEnabled ? "已排除空闲 · 不含本软件" : "空闲过滤已关闭 · 不含本软件";
                TopAppsCaption.Text = "按" + MetricName + "时长排序";
                ChartMetricLegend.Text = (en ? "Screen / " : "亮屏 / ") + MetricName;
                MainChart.MetricLabel = MetricName;
                MainChart.MetricIsLowerBound = _showRawForeground && summary.HasLegacyActivity;
                bool chartHasData = summary.HasData || (_showVisible && summary.VisibilityObservedSeconds > 0);
                if (IsMultiDay)
                {
                    ChartTitle.Text = _rangeDays == 30 ? LocalizationManager.Get("Card_MonthUsage") : LocalizationManager.Get("Card_WeekUsage");
                    ChartCaption.Text = RangeText() + " · 亮屏与" + MetricName + "时长";
                    MainChart.SetPeriodNotes(BuildWeekPeriodNotes(_rangeSummaries));
                    MainChart.SetData(_rangeSummaries.Select(d => d.ScreenSeconds).ToArray(), _rangeSummaries.Select(MetricTotal).ToArray(),
                        _rangeSummaries.Select(d => DateTime.TryParse(d.Date, out var date) ? date.ToString("M/d") : d.Date).ToArray(), chartHasData);
                    SetWeekCoverage(MainChart, _rangeSummaries);
                    int valid = _rangeSummaries.Count(d => d.HasData);
                    CoverageText.Text = valid == 0
                        ? "这段时间还没有可用记录，灰纹表示未记录。"
                        : $"已记录 {valid}/{_rangeDays} 天 · 悬停柱条查看每日亮屏与常用应用。";
                }
                else
                {
                    ChartTitle.Text = LocalizationManager.Get("Card_HourlyUsage");
                    ChartCaption.Text = _selectedDate.ToString("M 月 d 日") + " · 亮屏与" + MetricName + "时长";
                    bool detail = summary.HasHourlyDetails;
                    MainChart.SetPeriodNotes(detail ? BuildHourlyPeriodNotes(summary) : null);
                    MainChart.SetData(summary.ScreenHourly, _showVisible ? summary.VisibleHourly : _showRawForeground ? summary.RawForegroundHourly : summary.ForegroundHourly, Enumerable.Range(0, 24).Select(i => i.ToString("00")).ToArray(), chartHasData && detail,
                        summary.HasData && !detail ? "小时明细已过保留期，仍可查看每日汇总" : _showVisible ? "此日期尚未采集可见时间，历史无法补算" : "还没有记录，开始后时间会在这里呈现");
                    if (detail) SetHourlyCoverage(MainChart, summary, _selectedDate);
                    else MainChart.SetCoverage(Array.Empty<double>(), Array.Empty<double>());
                    CoverageText.Text = !summary.HasData ? "无记录 · 开始记录后时间会在这里呈现" :
                        (summary.FirstRecorded.HasValue ? "自 " + TimeZoneInfo.ConvertTimeBySystemTimeZoneId(summary.FirstRecorded.Value, _controller.TimeZoneId).ToString("HH:mm") + " 起记录 · 悬停柱条查看时段详情" : "悬停柱条查看各时段详情");
                }
                if (summary.HasLegacyActivity) CoverageText.Text += " " + LegacyActivityExplanation;
                if (_showVisible) CoverageText.Text = VisibilityExplanation + " 已采集窗口状态 " + FormatDuration(summary.VisibilityObservedSeconds) +
                    (summary.VisibilityFirstRecorded.HasValue ? "，本范围首次采集 " + TimeZoneInfo.ConvertTimeBySystemTimeZoneId(summary.VisibilityFirstRecorded.Value, _controller.TimeZoneId).ToString("M/d HH:mm") : "；此范围暂无可见状态记录") + "。";
                if (_page == "overview") RenderTopApps(summary.Apps);
            }
            catch (Exception ex)
            {
                ErrorBanner.Visibility = Visibility.Visible;
                ErrorText.Text = "读取记录时遇到问题：" + ex.Message;
            }
            finally { _rendering = false; }
        }

        private List<DaySummary> GetRangeCached(DateTime endingDate, int rangeDays, DateTime today)
        {
            int prefixLen = rangeDays - 1;
            if (_cachedRangeEnd == endingDate.Date && _cachedRangeDays == rangeDays &&
                _cachedRangePrefix != null && _cachedRangePrefix.Count == prefixLen)
            {
                var result = new List<DaySummary>(rangeDays);
                result.AddRange(_cachedRangePrefix);
                result.Add(_controller.GetDay(endingDate));
                return result;
            }
            var full = _controller.GetRange(endingDate.Date.AddDays(-prefixLen), endingDate.Date);
            if (endingDate.Date == today.Date && full.Count == rangeDays)
            {
                _cachedRangeEnd = endingDate.Date;
                _cachedRangeDays = rangeDays;
                _cachedRangePrefix = full.Take(prefixLen).ToList();
            }
            else
            {
                _cachedRangeEnd = null;
                _cachedRangeDays = 0;
                _cachedRangePrefix = null;
            }
            return full;
        }

        private void InvalidateWeekCache()
        {
            _cachedRangeEnd = null;
            _cachedRangeDays = 0;
            _cachedRangePrefix = null;
            _cachedPrevDate = null;
            _cachedPrevDay = null;
        }

        private void UpdateTrendPill(DaySummary summary)
        {
            if (IsMultiDay)
            {
                var validDays = _rangeSummaries.Where(d => d.HasData).ToList();
                if (validDays.Count == 0)
                {
                    TrendPill.Visibility = Visibility.Collapsed;
                    return;
                }
                double dailyAvg = validDays.Average(d => d.ForegroundSeconds);
                TrendText.Text = LocalizationManager.Pick($"日均 {FormatDuration(dailyAvg)}", $"Avg {FormatDuration(dailyAvg)}/d");
                TrendPill.Background = ThemeManager.GetBrush("AccentSoft");
                TrendPill.BorderBrush = ThemeManager.GetBrush("HeroBorder");
                TrendText.Foreground = ThemeManager.GetBrush("AccentText");
                var weekdays = validDays.Where(d => DateTime.TryParse(d.Date, out var dt) && dt.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Friday).ToList();
                var weekends = validDays.Where(d => DateTime.TryParse(d.Date, out var dt) && dt.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday).ToList();
                string tip = $"有记录 {validDays.Count}/{_rangeDays} 天 · 活跃日均 {FormatDuration(dailyAvg)}";
                if (weekdays.Count > 0) tip += $"\n工作日日均：{FormatDuration(weekdays.Average(d => d.ForegroundSeconds))}";
                if (weekends.Count > 0) tip += $"\n周末日均：{FormatDuration(weekends.Average(d => d.ForegroundSeconds))}";
                TrendPill.ToolTip = tip;
                TrendPill.Visibility = Visibility.Visible;
                return;
            }
            if (!summary.HasData || summary.ForegroundSeconds < 60)
            {
                TrendPill.Visibility = Visibility.Collapsed;
                return;
            }
            DateTime prevDate = _selectedDate.AddDays(-1);
            if (_cachedPrevDate != prevDate || _cachedPrevDay == null)
            {
                _cachedPrevDate = prevDate;
                _cachedPrevDay = _controller.GetDay(prevDate);
            }
            var prev = _cachedPrevDay;
            if (!prev.HasData || prev.ForegroundSeconds < 60)
            {
                TrendPill.Visibility = Visibility.Collapsed;
                return;
            }
            double delta = (summary.ForegroundSeconds - prev.ForegroundSeconds) / prev.ForegroundSeconds;
            int pct = (int)Math.Round(delta * 100);
            if (Math.Abs(pct) <= 2)
            {
                TrendText.Text = LocalizationManager.Pick("与前一日持平", "Same as prev day");
                TrendPill.Background = ThemeManager.GetBrush("StatusIdleBackground");
                TrendPill.BorderBrush = ThemeManager.GetBrush("Line");
                TrendText.Foreground = ThemeManager.GetBrush("Muted");
            }
            else if (pct > 0)
            {
                TrendText.Text = LocalizationManager.Pick($"较前一日 +{pct}%", $"+{pct}% vs prev");
                TrendPill.Background = ThemeManager.GetBrush("StatusWarningBackground");
                TrendPill.BorderBrush = ThemeManager.GetBrush("StatusWarning");
                TrendText.Foreground = ThemeManager.GetBrush("StatusWarning");
            }
            else
            {
                TrendText.Text = LocalizationManager.Pick($"较前一日 {pct}%", $"{pct}% vs prev");
                TrendPill.Background = ThemeManager.GetBrush("StatusGoodBackground");
                TrendPill.BorderBrush = ThemeManager.GetBrush("StatusGoodBorder");
                TrendText.Foreground = ThemeManager.GetBrush("StatusGood");
            }
            TrendPill.ToolTip = $"前一日（{_selectedDate.AddDays(-1):M/d}）活跃时长：{FormatDuration(prev.ForegroundSeconds)}";
            TrendPill.Visibility = Visibility.Visible;
        }

        private string[] BuildHourlyPeriodNotes(DaySummary summary)
        {
            var notes = new string[24];
            var map = _showVisible ? summary.AppVisibleHourly : _showRawForeground ? summary.AppForegroundHourly : summary.AppHourly;
            if (map == null || map.Count == 0) return notes;
            var names = summary.Apps.GroupBy(a => a.AppId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => string.IsNullOrWhiteSpace(g.First().Name) ? "未识别应用" : g.First().Name, StringComparer.OrdinalIgnoreCase);
            for (int h = 0; h < 24; h++)
            {
                var top = map.Select(p => (Id: p.Key, Seconds: h < p.Value.Length ? p.Value[h] : 0))
                    .Where(x => x.Seconds >= 10)
                    .OrderByDescending(x => x.Seconds)
                    .Take(2)
                    .ToList();
                if (top.Count > 0)
                    notes[h] = "常用：" + string.Join(" · ", top.Select(t => (names.TryGetValue(t.Id, out var n) ? n : t.Id) + " " + FormatDuration(t.Seconds)));
            }
            return notes;
        }

        private string[] BuildWeekPeriodNotes(List<DaySummary> days)
        {
            var notes = new string[days.Count];
            for (int i = 0; i < days.Count; i++)
            {
                var top = days[i].Apps.Where(a => AppSeconds(a) >= 30).OrderByDescending(AppSeconds).Take(2).ToList();
                if (top.Count > 0)
                    notes[i] = "常用：" + string.Join(" · ", top.Select(a => (string.IsNullOrWhiteSpace(a.Name) ? "未识别应用" : a.Name) + " " + FormatDuration(AppSeconds(a))));
            }
            return notes;
        }

        private static DaySummary Combine(List<DaySummary> days, int expectedDays = 7)
        {
            var apps = days.SelectMany(d => d.Apps).GroupBy(a => a.AppId, StringComparer.OrdinalIgnoreCase).Select(g => new AppUsage { AppId = g.Key, Name = g.Last().Name, Seconds = g.Sum(a => a.Seconds), ForegroundSeconds = g.Sum(a => a.ForegroundSeconds), VisibleSeconds = g.Sum(a => a.VisibleSeconds), MediaSeconds = g.Sum(a => a.MediaSeconds), GamepadSeconds = g.Sum(a => a.GamepadSeconds) }).OrderByDescending(a => a.Seconds).ToList();
            double foreground = days.Sum(d => d.ForegroundSeconds);
            foreach (var app in apps) app.Share = foreground > 0 ? app.Seconds / foreground : 0;
            return new DaySummary
            {
                ScreenSeconds = days.Sum(d => d.ScreenSeconds), ForegroundSeconds = foreground, LockedSeconds = days.Sum(d => d.LockedSeconds),
                RawForegroundSeconds = days.Sum(d => d.RawForegroundSeconds), HasLegacyActivity = days.Any(d => d.HasLegacyActivity),
                VisibleSeconds = days.Sum(d => d.VisibleSeconds), VisibilityObservedSeconds = days.Sum(d => d.VisibilityObservedSeconds), VisibilityFirstRecorded = days.Min(d => d.VisibilityFirstRecorded),
                VisibleHourly = SumHours(days.Select(d => d.VisibleHourly)), VisibilityObservedHourly = SumHours(days.Select(d => d.VisibilityObservedHourly)), AppVisibleHourly = SumAppHours(days.Select(d => d.AppVisibleHourly)),
                ObservedSeconds = days.Sum(d => d.ObservedSeconds), UnknownSeconds = days.Sum(d => d.UnknownSeconds), Apps = apps,
                ForegroundHourly = SumHours(days.Select(d => d.ForegroundHourly)), RawForegroundHourly = SumHours(days.Select(d => d.RawForegroundHourly)),
                ScreenHourly = SumHours(days.Select(d => d.ScreenHourly)), ObservedHourly = SumHours(days.Select(d => d.ObservedHourly)), UnknownHourly = SumHours(days.Select(d => d.UnknownHourly)),
                AppHourly = SumAppHours(days.Select(d => d.AppHourly)), AppForegroundHourly = SumAppHours(days.Select(d => d.AppForegroundHourly)),
                HasData = days.Any(d => d.HasData), HasGaps = days.Any(d => d.HasGaps) || days.Count(d => d.HasData) < expectedDays,
                HasHourlyDetails = days.All(d => d.HasHourlyDetails), FirstRecorded = days.Min(d => d.FirstRecorded), LastRecorded = days.Max(d => d.LastRecorded)
            };
        }

        private static double[] SumHours(IEnumerable<double[]> arrays) => Enumerable.Range(0, 24).Select(h => arrays.Sum(a => h < a.Length ? a[h] : 0)).ToArray();
        private static Dictionary<string, double[]> SumAppHours(IEnumerable<Dictionary<string, double[]>> maps) => maps.SelectMany(m => m)
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => SumHours(g.Select(p => p.Value)), StringComparer.OrdinalIgnoreCase);
        private string MetricName => _showVisible ? "可见" : _showRawForeground ? "前台" : "活跃";
        private double MetricTotal(DaySummary day) => _showVisible ? day.VisibleSeconds : _showRawForeground ? day.RawForegroundSeconds : day.ForegroundSeconds;
        private double AppSeconds(AppUsage app) => _showVisible ? app.VisibleSeconds : _showRawForeground ? app.ForegroundSeconds : app.Seconds;
        private double AppShare(AppUsage app)
        {
            double total = _summary == null ? 0 : MetricTotal(_summary);
            return total > 0 ? AppSeconds(app) / total : 0;
        }
        public const string LegacyActivityExplanation = "包含旧版本记录：前台时长的“≥”表示已知下限，旧的空闲归属无法精确补算。";
        public const string VisibilityExplanation = "可见时间按窗口范围估算，排除最小化、完全遮挡、其他虚拟桌面及只露出很小部分的窗口。同应用多窗口合并；不同应用可同时累计，总和可超过亮屏。包含无操作时段，不代表专注；透明及特殊窗口可能有误差。";
        public static string FormatForegroundDuration(double seconds, bool lowerBound) => (lowerBound ? "≥ " : "") + FormatDuration(seconds);

        private void RenderTopApps(List<AppUsage> apps)
        {
            var visible = apps.Where(a => !_controller.IsAppHidden(a.AppId) && AppSeconds(a) > 0)
                .OrderByDescending(AppSeconds).ToList();
            RenderCategoryBreakdown(visible);
            UpdateAppList(TopAppsHost, visible.Take(6).ToList(), false,
                _showVisible ? "此范围暂无可见时间" : "应用使用记录会出现在这里",
                _showVisible ? "仅记录升级后采集到的窗口状态，历史无法补算。" : "开始记录后，试着切换几个软件。");
        }

        private void PlayPageTransition(UIElement element)
        {
            var transform = new TranslateTransform(0, 6);
            element.RenderTransform = transform;
            element.Opacity = 0.35;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(145)) { EasingFunction = ease });
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(145)) { EasingFunction = ease });
        }

        private void UpdateLiveAppCard(bool enabled, bool paused, bool warning)
        {
            bool en = LocalizationManager.IsEnglish;
            string currentName = !enabled ? (en ? "Not started" : "等待开始")
                : paused ? (en ? "Paused" : "已暂停")
                : string.IsNullOrWhiteSpace(_controller.CurrentAppName) ? (en ? "Waiting..." : "等待前台应用")
                : _controller.CurrentAppName;
            CurrentAppText.Text = currentName;

            var badgeBrush = warning ? ThemeManager.GetBrush("StatusWarning")
                : (!enabled || paused) ? ThemeManager.GetBrush("Secondary")
                : ThemeManager.GetBrush("StatusGood");
            LiveCardDot.Fill = badgeBrush;
            LiveCardBadge.Foreground = badgeBrush;
            LiveCardBadge.Text = warning ? (en ? "Issue" : "异常")
                : !enabled ? (en ? "Idle" : "未开始")
                : paused ? (en ? "Paused" : "暂停")
                : (en ? "Live" : "活跃");

            string appId = _controller.CurrentAppId;
            if (!string.IsNullOrWhiteSpace(appId))
            {
                var todaySummary = _controller.GetDay(_controller.Today);
                var match = todaySummary.Apps.FirstOrDefault(a => string.Equals(a.AppId, appId, StringComparison.OrdinalIgnoreCase));
                LiveAppDurationText.Text = match != null && match.Seconds >= 1
                    ? (en ? "Today " + FormatDuration(match.Seconds) : "今日 " + FormatDuration(match.Seconds))
                    : (en ? "Tracking locally" : "本地实时记录中");
            }
            else
            {
                LiveAppDurationText.Text = en ? "100% Local · No cloud" : "本地零上传 · 隐私优先";
            }

            ImageSource? icon = null;
            if (!string.IsNullOrWhiteSpace(appId))
            {
                try { icon = _controller.GetAppIcon(appId); } catch { }
            }
            if (icon != null)
            {
                if (!ReferenceEquals(_liveIconSource, icon) || _liveIconAppId != appId)
                {
                    _liveIconSource = icon;
                    _liveIconAppId = appId;
                    LiveAppIcon.Background = Brushes.Transparent;
                    LiveAppIcon.Child = new Image { Source = icon, Width = 22, Height = 22, Stretch = Stretch.Uniform };
                }
            }
            else if (_liveIconSource != null || _liveIconAppId != currentName)
            {
                _liveIconSource = null;
                _liveIconAppId = currentName;
                string color = string.IsNullOrWhiteSpace(appId) ? "#6373F2" : AppColors[(int)((uint)StableHash(appId) % AppColors.Length)];
                LiveAppIcon.Background = Brush(color);
                string initial = string.IsNullOrWhiteSpace(currentName) ? "S"
                    : currentName.Substring(0, Math.Min(currentName.Length, currentName[0] <= 127 ? 2 : 1)).ToUpperInvariant();
                LiveAppIcon.Child = new TextBlock
                {
                    Text = initial, Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
            }
        }

        private void JumpToCategory(string categoryId)
        {
            _selectedCategory = categoryId;
            _page = "apps";
            _appPage = 0;
            bool prevReady = _ready;
            _ready = false;
            CategoryFilterBox.SelectedValue = categoryId;
            _ready = prevReady;
            Render();
        }

        private void JumpSettings_Click(object sender, RoutedEventArgs e)
        {
            string tag = (sender as Button)?.Tag as string ?? "appearance";
            FrameworkElement target = tag switch
            {
                "tracking" => SettingsTrackingCard,
                "wellness" => SettingsWellnessCard,
                "data" => SettingsDataCard,
                _ => SettingsAppearanceCard
            };
            target.BringIntoView();
        }

        private void RenderCategoryBreakdown(List<AppUsage> visibleApps)
        {
            double total = visibleApps.Sum(AppSeconds);
            if (total <= 1)
            {
                CategoryBreakdownPanel.Visibility = Visibility.Collapsed;
                return;
            }
            var grouped = visibleApps
                .GroupBy(a => _controller.GetAppCategory(a.AppId, a.Name), StringComparer.OrdinalIgnoreCase)
                .Select(g => (Info: AppCategoryCatalog.GetInfo(g.Key), Seconds: g.Sum(AppSeconds)))
                .Where(x => x.Seconds > 0.5)
                .OrderByDescending(x => x.Seconds)
                .ToList();
            if (grouped.Count == 0)
            {
                CategoryBreakdownPanel.Visibility = Visibility.Collapsed;
                return;
            }
            CategoryBarGrid.ColumnDefinitions.Clear();
            CategoryBarGrid.Children.Clear();
            CategoryLegendPanel.Children.Clear();
            bool en = LocalizationManager.IsEnglish;
            for (int i = 0; i < grouped.Count; i++)
            {
                var item = grouped[i];
                double share = item.Seconds / total;
                string catId = item.Info.Id;
                CategoryBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, share), GridUnitType.Star) });
                var seg = new Border
                {
                    Background = ThemeManager.LegacyBrush(item.Info.ColorHex),
                    Margin = i > 0 ? new Thickness(1.5, 0, 0, 0) : new Thickness(0),
                    Cursor = Cursors.Hand,
                    ToolTip = $"{(en ? item.Info.EnName : item.Info.ZhName)} · {FormatDuration(item.Seconds)} ({share:P0})\n" + (en ? "Click to filter apps" : "点击筛选此分类应用")
                };
                seg.MouseLeftButtonUp += (_, _) => JumpToCategory(catId);
                Grid.SetColumn(seg, i);
                CategoryBarGrid.Children.Add(seg);
            }
            foreach (var item in grouped.Take(4))
            {
                double share = item.Seconds / total;
                string catId = item.Info.Id;
                var legend = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 0, 10, 2),
                    Cursor = Cursors.Hand,
                    ToolTip = $"{(en ? item.Info.EnName : item.Info.ZhName)} · {FormatDuration(item.Seconds)}\n" + (en ? "Click to filter" : "点击筛选此分类")
                };
                legend.MouseLeftButtonUp += (_, _) => JumpToCategory(catId);
                legend.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = ThemeManager.LegacyBrush(item.Info.ColorHex), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
                var txt = new TextBlock { Text = $"{(en ? item.Info.EnName : item.Info.ZhName)} {share:P0}", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
                txt.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                legend.Children.Add(txt);
                CategoryLegendPanel.Children.Add(legend);
            }
            CategoryBreakdownPanel.Visibility = Visibility.Visible;
        }

        private void RenderAllApps(List<AppUsage> apps)
        {
            string search = SearchBox.Text?.Trim() ?? "";
            if (search != _lastAppSearch) { _appPage = 0; _lastAppSearch = search; }
            var visibleApps = apps.Where(a => !_controller.IsAppHidden(a.AppId) && AppSeconds(a) > 0).ToList();
            var filtered = visibleApps.Where(a =>
                a.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) &&
                (_selectedCategory == "all" || string.Equals(_controller.GetAppCategory(a.AppId, a.Name), _selectedCategory, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(AppSeconds).ToList();
            int pages = Math.Max(1, (filtered.Count + AppsPerPage - 1) / AppsPerPage);
            _appPage = Math.Clamp(_appPage, 0, pages - 1);
            AppPages.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            AppPageText.Text = (_appPage + 1) + " / " + pages;
            PreviousAppPage.IsEnabled = _appPage > 0;
            NextAppPage.IsEnabled = _appPage + 1 < pages;
            AppDurationHeading.Text = MetricName + "时长";
            bool hasFilter = search.Length > 0 || _selectedCategory != "all";
            AppCountText.Text = (hasFilter ? "匹配 " + filtered.Count + " / " : "") + "共 " + visibleApps.Count + " 个应用与系统条目 · 按" + MetricName + "时长排序";
            AppBarCaptionText.Text = RangeText() + " · " + MetricName + "时长 · " + (filtered.Count == 0 ? (hasFilter ? "没有匹配的应用" : "暂无应用记录") : "显示前 " + Math.Min(AppUsageBarChart.MaximumRows, filtered.Count) + " 个");
            AppsBarChart.SetApps(filtered, hasFilter ? "没有匹配的应用，试试其他筛选条件。" : "这段时间还没有应用使用记录。开启记录后切换几个软件即可查看。",
                _showRawForeground, _summary?.HasLegacyActivity == true, _summary == null ? 0 : MetricTotal(_summary), _showVisible, _controller.GetAppIcon);
            AppBarCoverageText.Text = "柱条从零起按时长比较，占比按所选范围全部应用计算，不含本软件。点击柱条查看详情。" +
                (_summary?.HasGaps == true ? " 仅含实际已记录区间，未记录时段不代表零使用。" : "") +
                (_showRawForeground && _summary?.HasLegacyActivity == true ? " 前台柱条为已知下限，占比也仅按已知时长计算。" : "");
            if (_showVisible) AppBarCoverageText.Text = VisibilityExplanation + " 占比按应用可见时间之和计算。已采集窗口状态 " + FormatDuration(_summary?.VisibilityObservedSeconds ?? 0) + "；旧记录无法补算。";
            UpdateAppList(AllAppsHost, filtered.Skip(_appPage * AppsPerPage).Take(AppsPerPage).ToList(), true, hasFilter ? "没有找到匹配的应用" : "这段时间还没有应用记录", hasFilter ? "试试其他名称或分类。" : "开启记录后，前台软件会自动出现在这里。");
        }
        private void PreviousApps_Click(object sender, RoutedEventArgs e) { _appPage = Math.Max(0, _appPage - 1); Render(); }
        private void NextApps_Click(object sender, RoutedEventArgs e) { _appPage++; Render(); }

        private sealed class AppRowView
        {
            public Button Button = new Button();
            public TextBlock NameText = new TextBlock();
            public Border CategoryBadge = new Border();
            public TextBlock CategoryText = new TextBlock();
            public Border LimitBadge = new Border();
            public TextBlock LimitText = new TextBlock();
            public TextBlock DurationText = new TextBlock();
            public TextBlock? PercentText;
            public Border Icon = new Border();
            public Border? Track;
            public Border? Fill;
            public ImageSource? IconSource;
            public string FallbackName = "";
            public double Share;
        }

        private void UpdateAppList(StackPanel host, List<AppUsage> apps, bool full, string emptyTitle, string emptyCaption, bool compact = false)
        {
            if (!_rowCaches.TryGetValue(host, out var cache)) { cache = new Dictionary<string, AppRowView>(StringComparer.OrdinalIgnoreCase); _rowCaches[host] = cache; }
            if (apps.Count == 0)
            {
                string marker = "empty:" + emptyTitle;
                if (host.Children.Count != 1 || (host.Children[0] as FrameworkElement)?.Tag as string != marker)
                {
                    host.Children.Clear();
                    var empty = (FrameworkElement)EmptyMessage(emptyTitle, emptyCaption);
                    empty.Tag = marker;
                    if (compact) empty.Margin = new Thickness(8, 14, 8, 14);
                    host.Children.Add(empty);
                }
                cache.Clear();
                return;
            }
            IInputElement? focused = host.IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
            var desired = new List<Button>();
            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            double topSeconds = apps.Count > 0 ? Math.Max(1, AppSeconds(apps[0])) : 1;
            int rank = 0;
            foreach (var app in apps)
            {
                string id = app.AppId ?? "unknown-app";
                if (!activeIds.Add(id)) continue;
                if (!cache.TryGetValue(id, out var row)) { row = CreateAppRow(full, compact); cache[id] = row; }
                UpdateAppRow(row, app, topSeconds, rank++);
                desired.Add(row.Button);
            }
            // Keep the exact button instances when only their text/values changed.
            // Reorder existing instances only when the app order itself changes.
            for (int i = 0; i < desired.Count; i++)
            {
                if (i < host.Children.Count && ReferenceEquals(host.Children[i], desired[i])) continue;
                if (host.Children.Contains(desired[i])) host.Children.Remove(desired[i]);
                host.Children.Insert(i, desired[i]);
            }
            while (host.Children.Count > desired.Count) host.Children.RemoveAt(host.Children.Count - 1);
            foreach (string id in cache.Keys.Where(id => !activeIds.Contains(id)).ToList()) cache.Remove(id);
            if (focused != null && focused is DependencyObject focusObject && IsAncestorOf(focusObject)) Keyboard.Focus(focused);
        }

        private AppRowView CreateAppRow(bool full, bool compact)
        {
            var row = new AppRowView();
            row.CategoryText = new TextBlock { FontSize = 10, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
            row.CategoryBadge = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = row.CategoryText
            };
            row.LimitText = new TextBlock { FontSize = 10, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
            row.LimitBadge = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed, Child = row.LimitText
            };

            Grid BuildNameCluster(double fontSize, FontWeight weight)
            {
                var cluster = new Grid { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                cluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cluster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.NameText = new TextBlock
                {
                    FontSize = fontSize, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center, MaxWidth = full ? 260 : 126
                };
                Grid.SetColumn(row.NameText, 0);
                Grid.SetColumn(row.CategoryBadge, 1);
                Grid.SetColumn(row.LimitBadge, 2);
                cluster.Children.Add(row.NameText);
                cluster.Children.Add(row.CategoryBadge);
                cluster.Children.Add(row.LimitBadge);
                return cluster;
            }

            if (!full)
            {
                // Scheme A Bento row: icon + name + category/limit badge + duration over sleek pill bar.
                var stack = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
                var topLine = new Grid();
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Icon = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                var nameCluster = BuildNameCluster(13, FontWeights.Medium);
                row.DurationText = new TextBlock { FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                row.DurationText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                Typography.SetNumeralAlignment(row.DurationText, FontNumeralAlignment.Tabular);
                Grid.SetColumn(nameCluster, 1);
                Grid.SetColumn(row.DurationText, 2);
                topLine.Children.Add(row.Icon);
                topLine.Children.Add(nameCluster);
                topLine.Children.Add(row.DurationText);
                stack.Children.Add(topLine);

                row.Track = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(26, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                row.Track.SetResourceReference(Border.BackgroundProperty, "ProgressTrack");
                row.Fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
                row.Track.SizeChanged += (_, _) => UpdateProgress(row);
                row.Track.Child = row.Fill;
                stack.Children.Add(row.Track);

                row.Button = new Button { Content = stack, Style = (Style)FindResource("RowButton"), Padding = new Thickness(6, 2, 6, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                row.Button.Click += (_, _) => { if (row.Button.Tag is AppUsage current) ShowAppDetails(current, compact ? _controller.Today : _selectedDate, compact ? 1 : _rangeDays); };
                return row;
            }

            var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            row.Icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(row.Icon);
            var fullCluster = BuildNameCluster(13, FontWeights.Normal);
            Grid.SetColumn(fullCluster, 1); grid.Children.Add(fullCluster);
            row.DurationText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            Typography.SetNumeralAlignment(row.DurationText, FontNumeralAlignment.Tabular);
            Grid.SetColumn(row.DurationText, 2); grid.Children.Add(row.DurationText);
            row.PercentText = new TextBlock { FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            row.PercentText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Typography.SetNumeralAlignment(row.PercentText, FontNumeralAlignment.Tabular);
            Grid.SetColumn(row.PercentText, 3); grid.Children.Add(row.PercentText);
            row.Button = new Button { Content = grid, Style = (Style)FindResource("RowButton"), Padding = new Thickness(6, 2, 6, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            row.Button.Click += (_, _) => { if (row.Button.Tag is AppUsage current) ShowAppDetails(current, compact ? _controller.Today : _selectedDate, compact ? 1 : _rangeDays); };
            return row;
        }

        private static void UpdateProgress(AppRowView row)
        {
            if (row.Fill != null && row.Track != null)
                row.Fill.Width = Math.Max(0, row.Track.ActualWidth * Math.Clamp(row.Share, 0, 1));
        }

        private void UpdateAppRow(AppRowView row, AppUsage app, double topSeconds, int rank)
        {
            row.Button.Tag = app;
            string name = string.IsNullOrWhiteSpace(app.Name) ? "未识别应用" : app.Name;
            string color = AppColors[(int)((uint)StableHash(app.AppId ?? name) % AppColors.Length)];
            row.NameText.Text = name;
            row.NameText.ToolTip = name;

            // Scheme A Category Badge & Optional Daily Soft Limit Progress Badge
            bool en = LocalizationManager.IsEnglish;
            var catInfo = AppCategoryCatalog.GetInfo(_controller.GetAppCategory(app.AppId ?? "", name));
            var catColor = (Color)ColorConverter.ConvertFromString(catInfo.ColorHex);
            var catBg = new SolidColorBrush(Color.FromArgb(_controller.DarkMode ? (byte)0x2E : (byte)0x20, catColor.R, catColor.G, catColor.B));
            catBg.Freeze();
            var catFg = new SolidColorBrush(_controller.DarkMode
                ? Color.FromRgb((byte)Math.Min(255, catColor.R + 48), (byte)Math.Min(255, catColor.G + 48), (byte)Math.Min(255, catColor.B + 48))
                : catColor);
            catFg.Freeze();
            row.CategoryBadge.Background = catBg;
            row.CategoryText.Foreground = catFg;
            row.CategoryText.Text = en ? catInfo.EnName : catInfo.ZhName;

            int? dailyLimit = !IsMultiDay && _selectedDate == _controller.Today ? _controller.GetAppDailyLimitMinutes(app.AppId ?? "") : null;
            if (dailyLimit is int limitMins && limitMins > 0)
            {
                int usedPct = (int)Math.Round(app.Seconds / (limitMins * 60d) * 100);
                bool exceeded = usedPct >= 100;
                row.LimitBadge.Background = ThemeManager.GetBrush("StatusWarningBackground");
                row.LimitText.Foreground = ThemeManager.GetBrush(exceeded ? "Danger" : "StatusWarning");
                row.LimitText.Text = en ? $"{usedPct}% limit" : $"限额 {usedPct}%";
                row.LimitBadge.Visibility = Visibility.Visible;
            }
            else
            {
                row.LimitBadge.Visibility = Visibility.Collapsed;
            }
            bool legacy = _summary?.HasLegacyActivity == true;
            double share = AppShare(app);
            row.Share = topSeconds > 0 ? Math.Clamp(AppSeconds(app) / topSeconds, 0, 1) : share;
            row.DurationText.Text = _showRawForeground ? FormatForegroundDuration(app.ForegroundSeconds, legacy) : FormatDuration(AppSeconds(app));
            System.Windows.Automation.AutomationProperties.SetName(row.Button, name + "，" + MetricName + "时长 " + row.DurationText.Text + "，打开应用详情");
            row.Button.ToolTip = name + "\n活跃 " + FormatDuration(app.Seconds) + "\n前台 " + FormatForegroundDuration(app.ForegroundSeconds, legacy) + "\n可见 " + FormatDuration(app.VisibleSeconds) + "\n点击查看详情" + (legacy ? "\n" + LegacyActivityExplanation : "");
            if (row.PercentText != null) row.PercentText.Text = share.ToString("P0", CultureInfo.CurrentCulture);
            if (row.Fill != null)
            {
                row.Fill.SetResourceReference(Border.BackgroundProperty, "ProgressBarBrush");
                row.Fill.Opacity = Math.Max(0.45, 1.0 - rank * 0.12);
            }
            UpdateProgress(row);
            if (row.Icon.Parent == null) return;
            ImageSource? applicationIcon = null;
            try { applicationIcon = _controller.GetAppIcon(app.AppId ?? "unknown-app"); } catch { }
            if (applicationIcon != null)
            {
                if (!ReferenceEquals(row.IconSource, applicationIcon))
                {
                    row.Icon.Background = Brushes.Transparent;
                    row.Icon.Child = new Image { Source = applicationIcon, Width = row.Icon.Width - 2, Height = row.Icon.Height - 2, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    row.IconSource = applicationIcon;
                }
            }
            else if (row.IconSource != null || row.FallbackName != name)
            {
                row.IconSource = null;
                row.FallbackName = name;
                row.Icon.Background = Brush(color);
                row.Icon.Child = new TextBlock { Text = name.Substring(0, Math.Min(name.Length, name[0] <= 127 ? 2 : 1)).ToUpperInvariant(), Foreground = Brushes.White, FontSize = row.Icon.Width <= 22 ? 9 : 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            }
        }

        private static int StableHash(string value)
        {
            unchecked { int result = 17; foreach (char c in value) result = result * 31 + c; return result; }
        }

        private UIElement EmptyMessage(string title, string caption)
        {
            var panel = new StackPanel { Margin = new Thickness(10, 24, 10, 24), HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = "◷", FontSize = 28, Foreground = Brush("#C8CAE7"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 13) });
            panel.Children.Add(new TextBlock { Text = title, FontSize = 11, Foreground = Brush("#818BA1"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = caption, FontSize = 10, Foreground = Brush("#A8AFBF"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            return panel;
        }

        private DateTime StatisticsNow()
        {
            return TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.Now, _controller.TimeZoneId).DateTime;
        }

        private void SetHourlyCoverage(UsageChart chart, DaySummary day, DateTime date)
        {
            DateTime now = StatisticsNow();
            bool[] future = Enumerable.Range(0, 24).Select(h => date.Date > now.Date || (date.Date == now.Date && h > now.Hour)).ToArray();
            double[] expected = Enumerable.Range(0, 24).Select(h => date.Date < now.Date ? 3600d : date.Date > now.Date ? 0d : Math.Clamp(now.TimeOfDay.TotalSeconds - h * 3600, 0, 3600)).ToArray();
            chart.SetCoverage(_showVisible ? day.VisibilityObservedHourly : day.ObservedHourly, _showVisible ? Array.Empty<double>() : day.UnknownHourly, future, expected,
                _showVisible && !chart.ForegroundOnly ? day.ObservedHourly : null);
        }

        private void SetWeekCoverage(UsageChart chart, List<DaySummary> days)
        {
            DateTime now = StatisticsNow();
            DateTime[] dates = days.Select(d => DateTime.TryParse(d.Date, out var date) ? date.Date : now.Date).ToArray();
            chart.SetCoverage(days.Select(d => _showVisible ? d.VisibilityObservedSeconds : d.ObservedSeconds).ToArray(), days.Select(d => _showVisible ? 0 : d.UnknownSeconds).ToArray(), dates.Select(d => d > now.Date).ToArray(),
                dates.Select(d => d < now.Date ? 86400d : d > now.Date ? 0d : now.TimeOfDay.TotalSeconds).ToArray(),
                _showVisible && !chart.ForegroundOnly ? days.Select(d => d.ObservedSeconds).ToArray() : null);
        }

        private void ShowAppDetails(AppUsage app, DateTime selectedDate, int rangeDays)
        {
            Safe(() =>
            {
                bool multiDay = rangeDays > 1;
                var weekDays = _controller.GetWeek(selectedDate);
                var day = _controller.GetDay(selectedDate);
                var selected = multiDay ? Combine(rangeDays == 7 ? weekDays : _controller.GetRange(selectedDate.AddDays(-(rangeDays - 1)), selectedDate), rangeDays) : day;
                var dialog = new AppDetailsWindow(
                    this, _controller, app, selectedDate, multiDay,
                    _showRawForeground, _showVisible, day, weekDays, selected,
                    SetHourlyCoverage, SetWeekCoverage);
                dialog.ShowDialog();
                Render();
            });
        }

        public static string FormatDuration(double seconds)
        {
            seconds = Math.Max(0, seconds);
            if (seconds < 60) return ((int)Math.Floor(seconds)).ToString(CultureInfo.InvariantCulture) + "秒";
            int totalMinutes = (int)Math.Floor(seconds / 60);
            int remSeconds = (int)Math.Floor(seconds) % 60;
            if (totalMinutes < 60)
                return remSeconds == 0 ? totalMinutes + "分" : totalMinutes + "分" + remSeconds.ToString("00", CultureInfo.InvariantCulture) + "秒";
            int hours = totalMinutes / 60;
            int remMinutes = totalMinutes % 60;
            return remMinutes == 0 ? hours + "小时" : hours + "小时" + remMinutes.ToString("00", CultureInfo.InvariantCulture) + "分";
        }

        private DateTime RangeStartDate => _rangeDays > 1 ? _selectedDate.AddDays(-(_rangeDays - 1)) : _selectedDate;
        private string RangeText() => _rangeDays > 1 ? RangeStartDate.ToString("yyyy/M/d") + " — " + _selectedDate.ToString("M/d") : _selectedDate.ToString("yyyy/M/d");
        private static Brush Brush(string color) => ThemeManager.LegacyBrush(color);
        private void ChartDetails_Click(object sender, RoutedEventArgs e) =>
            Safe(() => MainChart.ShowDetails((_rangeDays == 30 ? "近 30 天" : _rangeDays == 7 ? "近 7 天" : _selectedDate.ToString("M 月 d 日")) + " · 亮屏与" + MetricName + "明细"));

        private bool AcceptSelection => _ready && !_rendering;

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!AcceptSelection) return;
            _page = (sender as RadioButton)?.Tag as string ?? "overview";
            Render();
        }

        private void AllApps_Click(object sender, RoutedEventArgs e) { _page = "apps"; Render(); }
        private void PrevDate_Click(object sender, RoutedEventArgs e) => SelectDate(_selectedDate.AddDays(-1), 1);
        private void NextDate_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedDate < _controller.Today) SelectDate(_selectedDate.AddDays(1), 1);
        }
        private void Today_Checked(object sender, RoutedEventArgs e) { if (AcceptSelection) SelectDate(_controller.Today, 1); }
        private void Yesterday_Checked(object sender, RoutedEventArgs e) { if (AcceptSelection) SelectDate(_controller.Today.AddDays(-1), 1); }
        private void Week_Checked(object sender, RoutedEventArgs e) { if (AcceptSelection) SelectDate(_controller.Today, 7); }
        private void Month_Checked(object sender, RoutedEventArgs e) { if (AcceptSelection) SelectDate(_controller.Today, 30); }
        private void ActiveMetric_Checked(object sender, RoutedEventArgs e) => SelectMetric(showVisible: false, showFront: false);
        private void ForegroundMetric_Checked(object sender, RoutedEventArgs e) => SelectMetric(showVisible: false, showFront: true);
        private void VisibleMetric_Checked(object sender, RoutedEventArgs e) => SelectMetric(showVisible: true, showFront: false);

        private void SelectMetric(bool showVisible, bool showFront)
        {
            if (!AcceptSelection) return;
            _showVisible = showVisible;
            _showRawForeground = showFront;
            _appPage = 0;
            Render();
        }
        private void CategoryFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!AcceptSelection) return;
            _selectedCategory = CategoryFilterBox.SelectedValue as string ?? "all";
            _appPage = 0;
            if (_summary != null) RenderAllApps(_summary.Apps);
        }
        private void Background_Click(object sender, RoutedEventArgs e) => Safe(() => BackgroundRequested?.Invoke());
        private void VisibilityDetection_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.VisibilityDetectionEnabled = VisibilityDetectionCheck.IsChecked == true); }
        private void SelectDate(DateTime date, int rangeDays) { _selectedDate = date.Date; _rangeDays = rangeDays; _followToday = rangeDays > 1 || _selectedDate == _controller.Today; _ready = false; DateSelector.SelectedDate = _selectedDate; _ready = true; Render(); }
        private void Date_Changed(object? sender, SelectionChangedEventArgs e) { if (_ready && !_rendering && DateSelector.SelectedDate.HasValue) { _selectedDate = DateSelector.SelectedDate.Value.Date; _rangeDays = 1; _followToday = _selectedDate == _controller.Today; Render(); } }
        private void Collapse_Click(object sender, RoutedEventArgs e) => Safe(() => WidgetRequested?.Invoke());
        private void Pin_Click(object sender, RoutedEventArgs e) => Safe(() => { _controller.AlwaysOnTop = !_controller.AlwaysOnTop; Render(); });
        private void DockMinimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
        private void DockMaximize_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }
        private void DockClose_Click(object sender, RoutedEventArgs e) => Close();
        private void WidgetMode_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.WidgetEnabled = WidgetModeCheck.IsChecked == true); }
        private void AutoRecord_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.AutoRecord = AutoRecordCheck.IsChecked == true); }
        private void AutoStartWidget_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.AutoStartWidget = AutoStartWidgetCheck.IsChecked == true); }
        private void IdleFilter_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.IdleFilterEnabled = IdleFilterCheck.IsChecked == true); }
        private void MediaDetection_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.MediaDetectionEnabled = MediaDetectionCheck.IsChecked == true); }
        private void GamepadDetection_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.GamepadDetectionEnabled = GamepadDetectionCheck.IsChecked == true); }
        private void IdleTimeout_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_ready && !_rendering && int.TryParse(IdleTimeoutSelector.SelectedValue as string, out int minutes))
                Safe(() => _controller.IdleTimeoutMinutes = minutes);
        }
        private void Theme_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _rendering) return;
            Safe(() =>
            {
                string? mode = ThemeSelector.SelectedValue as string;
                if (mode == "system") _controller.FollowSystemTheme = true;
                else if (mode is "light" or "dark") _controller.DarkMode = mode == "dark";
            });
        }
        private void Language_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _rendering) return;
            Safe(() =>
            {
                if (LanguageSelector.SelectedValue is string lang && AppSettings.IsValidLanguage(lang))
                    _controller.Language = lang;
            });
        }
        private void BreakReminder_Changed(object sender, RoutedEventArgs e)
        {
            if (_ready && !_rendering) Safe(() => _controller.BreakReminderEnabled = BreakReminderCheck.IsChecked == true);
        }
        private void BreakReminderMinutes_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_ready && !_rendering && int.TryParse(BreakReminderSelector.SelectedValue as string, out int minutes))
                Safe(() => _controller.BreakReminderMinutes = minutes);
        }
        private void ClearHiddenApps_Click(object sender, RoutedEventArgs e)
        {
            Safe(() =>
            {
                _controller.ClearHiddenApps();
                ShowToast(LocalizationManager.Get("Toast_AppUnhidden"));
                Render();
            });
        }
        private void Retention_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _rendering) return;
            if (int.TryParse(DetailRetentionSelector.SelectedValue as string, out int detail) &&
                int.TryParse(SummaryRetentionSelector.SelectedValue as string, out int summary))
            {
                Safe(() =>
                {
                    _controller.SetRetentionPolicy(detail, summary);
                    ShowToast(LocalizationManager.Pick("数据保留策略已更新", "Retention policy saved"));
                });
            }
        }
        private void PointerGlow_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready || _rendering) return;
            Safe(() =>
            {
                bool enabled = PointerGlowCheck.IsChecked == true;
                _controller.PointerGlowEnabled = enabled;
                PointerGlow.SetGlobalEnabled(enabled);
            });
        }
        private void Topmost_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => _controller.AlwaysOnTop = TopmostCheck.IsChecked == true); }
        private void Exit_Click(object sender, RoutedEventArgs e) => _controller.Exit();
        private void Refresh_Click(object sender, RoutedEventArgs e) => Safe(() => { InvalidateWeekCache(); _controller.Refresh(); Render(); ShowToast(LocalizationManager.Get("Toast_Refreshed")); });
        private void Start_Click(object sender, RoutedEventArgs e) => StartRecording();
        private void StartRecording() => Safe(() =>
        {
            _controller.StartRecording();
            try { _controller.AutoStart = WelcomeAutoStart.IsChecked == true; }
            catch (Exception ex) { ThemedDialog.ShowInfo(this, "自启动设置", "已经开始记录，但自启动设置未完成：\n" + ex.Message + "\n\n你可以稍后在设置中重试。"); }
            Render();
        });
        private void StatusPill_Click(object sender, MouseButtonEventArgs e) => Pause_Click(sender, new RoutedEventArgs());
        private void Pause_Click(object sender, RoutedEventArgs e) { if (!_controller.IsRecordingEnabled) StartRecording(); else Safe(() => { _controller.TogglePause(); Render(); }); }
        private void Search_Changed(object sender, TextChangedEventArgs e) { if (_ready && _summary != null) RenderAllApps(_summary.Apps); }
        private void AutoStart_Changed(object sender, RoutedEventArgs e) { if (_ready && !_rendering) Safe(() => { _controller.AutoStart = AutoStartCheck.IsChecked == true; }); }
        private void OpenData_Click(object sender, RoutedEventArgs e) => Safe(() => _controller.OpenDataDirectory());

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            string suffix = _rangeDays == 30 ? "-近30天" : _rangeDays == 7 ? "-近7天" : "";
            var dialog = new SaveFileDialog { Title = "导出使用记录", InitialDirectory = System.IO.Path.GetDirectoryName(_controller.DataDirectory) ?? _controller.DataDirectory, FileName = "屏幕时间-" + _selectedDate.ToString("yyyy-MM-dd") + suffix + ".csv", Filter = "CSV 表格 (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true };
            if (dialog.ShowDialog(this) == true) Safe(() => { _controller.ExportCsv(dialog.FileName, RangeStartDate, _selectedDate); ShowToast(LocalizationManager.Get("Toast_CsvExported")); });
        }

        private void Backup_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = LocalizationManager.Pick("导出完整本地备份", "Create Local Backup"),
                InitialDirectory = System.IO.Path.GetDirectoryName(_controller.DataDirectory) ?? _controller.DataDirectory,
                FileName = "ScreenTime-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".zip",
                Filter = "备份压缩包 (*.zip)|*.zip",
                DefaultExt = ".zip",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) == true)
                Safe(() =>
                {
                    var result = _controller.CreateBackup(dialog.FileName);
                    ShowToast(LocalizationManager.Pick($"备份完成（含 {result.DailyFiles} 天记录）", $"Backup created ({result.DailyFiles} daily files)"));
                });
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationManager.Pick("选择备份文件进行恢复", "Select Backup Zip to Restore"),
                InitialDirectory = System.IO.Path.GetDirectoryName(_controller.DataDirectory) ?? _controller.DataDirectory,
                Filter = "备份压缩包 (*.zip)|*.zip"
            };
            if (dialog.ShowDialog(this) != true) return;
            if (!ThemedDialog.Confirm(this,
                LocalizationManager.Pick("确认从备份恢复数据", "Restore From Backup"),
                LocalizationManager.Pick("恢复将用备份包中的记录覆盖对应日期，当前数据会先自动快照保存到 pre-restore 文件夹中，确保零丢失。是否继续？",
                    "Restoring will replace matching dates from the archive. Current data is snapshotted to a pre-restore folder first. Continue?"),
                confirmText: LocalizationManager.Pick("开始恢复", "Restore")))
                return;
            Safe(() =>
            {
                var result = _controller.RestoreBackup(dialog.FileName);
                InvalidateWeekCache();
                Render();
                ShowToast(LocalizationManager.Pick($"已恢复 {result.RestoredFiles} 个文件，原数据已留存快照", $"Restored {result.RestoredFiles} files (snapshot saved)"));
            });
        }

        private void ExportDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "导出本地诊断日志包",
                InitialDirectory = System.IO.Path.GetDirectoryName(_controller.DataDirectory) ?? _controller.DataDirectory,
                FileName = "ScreenTime-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".zip",
                Filter = "诊断包 (*.zip)|*.zip",
                DefaultExt = ".zip",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) == true)
                Safe(() =>
                {
                    _controller.ExportDiagnostics(dialog.FileName);
                    ShowToast(LocalizationManager.Get("Toast_DiagExported"));
                });
        }

        private void DeleteDate_Click(object sender, RoutedEventArgs e)
        {
            if (ThemedDialog.Confirm(this,
                LocalizationManager.Pick("删除选定记录", "Delete Selected Records"),
                "确定删除 " + RangeText() + " 已有的使用记录？\n\n明细和汇总会一起删除，无法撤销。删除不会停止之后的记录。",
                confirmText: LocalizationManager.Get("Dialog_DeleteConfirm"), danger: true))
                Safe(() => { InvalidateWeekCache(); _controller.DeleteRange(RangeStartDate, _selectedDate); Render(); ShowToast(LocalizationManager.Pick("已删除选定范围记录", "Selected records deleted")); });
        }

        private void DeleteAll_Click(object sender, RoutedEventArgs e)
        {
            if (ThemedDialog.Confirm(this,
                LocalizationManager.Pick("删除全部记录", "Delete All Records"),
                "确定删除所有已有的使用记录？\n\n明细、每日汇总及本程序管理的备份都会清除，无法撤销。已导出的文件不会删除。\n\n之后是否继续记录取决于当前记录开关。",
                confirmText: LocalizationManager.Get("Dialog_DeleteConfirm"), danger: true))
                Safe(() => { InvalidateWeekCache(); _controller.DeleteAll(); Render(); ShowToast(LocalizationManager.Pick("已清空全部使用记录", "All usage records cleared")); });
        }

        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex) { ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message); }
        }
    }
}
