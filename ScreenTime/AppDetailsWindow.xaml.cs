using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ScreenTime;

public partial class AppDetailsWindow : Window
{
    private static readonly string[] AppColors = { "#6373F2", "#34B89A", "#E5A04B", "#4A9CE8", "#D46E9E", "#7C8AA6" };
    private readonly IAppController _controller;
    private readonly string _appId;
    private readonly string _displayName;
    private readonly string _dayDetailsTitle;
    private readonly string _weekDetailsTitle;
    private bool _ready;

    public AppDetailsWindow(
        Window owner,
        IAppController controller,
        AppUsage app,
        DateTime selectedDate,
        bool isWeek,
        bool showRawForeground,
        bool showVisible,
        DaySummary day,
        List<DaySummary> days,
        DaySummary selected,
        Action<UsageChart, DaySummary, DateTime> applyHourlyCoverage,
        Action<UsageChart, List<DaySummary>> applyWeekCoverage)
    {
        _controller = controller;
        _appId = app.AppId;
        InitializeComponent();
        Owner = owner;
        FontFamily = owner.FontFamily;

        var selectedApp = selected.Apps.FirstOrDefault(a => string.Equals(a.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)) ?? app;
        string displayName = string.IsNullOrWhiteSpace(app.Name) ? "未识别应用" : app.Name;
        _displayName = displayName;
        string metricName = showVisible ? "可见" : showRawForeground ? "前台" : "活跃";
        double AppSeconds(AppUsage item) => showVisible ? item.VisibleSeconds : showRawForeground ? item.ForegroundSeconds : item.Seconds;

        Title = displayName + " · 使用详情";
        CaptionTitle.Text = Title;
        AppNameText.Text = displayName;
        RangeText.Text = isWeek
            ? selectedDate.AddDays(-6).ToString("yyyy/M/d") + " — " + selectedDate.ToString("M/d")
            : selectedDate.ToString("yyyy/M/d");

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            WindowChrome.GetWindowChrome(this).GlassFrameThickness = new Thickness(1);
            SourceInitialized += (_, _) =>
            {
                int pref = 2;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref pref, sizeof(int));
            };
        }
        ThemeManager.Apply(this, _controller.DarkMode);

        ApplyIcon();
        _controller.IconsUpdated += OnIconsUpdated;
        Closed += (_, _) => _controller.IconsUpdated -= OnIconsUpdated;

        ActiveDurationText.Text = MainWindow.FormatDuration(selectedApp.Seconds);
        ForegroundDurationText.Text = MainWindow.FormatForegroundDuration(selectedApp.ForegroundSeconds, selected.HasLegacyActivity);
        VisibleDurationText.Text = selected.VisibilityObservedSeconds > 0 ? MainWindow.FormatDuration(selectedApp.VisibleSeconds) : "—";
        VisibleCaptionText.Text = selected.VisibilityObservedSeconds > 0 ? "多窗口并行估算" : "尚未采集";

        EvidenceText.Text = "补充计时：媒体推测 " + MainWindow.FormatDuration(selectedApp.MediaSeconds) +
            " · 手柄输入 " + MainWindow.FormatDuration(selectedApp.GamepadSeconds) + "（已计入活跃，不重复累加）";
        if (selected.HasLegacyActivity)
        {
            LegacyText.Text = MainWindow.LegacyActivityExplanation;
            LegacyText.Visibility = Visibility.Visible;
        }

        int? selectedMinutes = _controller.GetAppIdleTimeoutMinutes(_appId);
        var options = new[]
        {
            ("global", "跟随全局（" + _controller.IdleTimeoutMinutes + " 分钟）"),
            ("1", "1 分钟"), ("3", "3 分钟"), ("5", "5 分钟"),
            ("10", "10 分钟"), ("15", "15 分钟"), ("30", "30 分钟"),
            ("0", "在前台时始终计时")
        };
        string selectedTag = selectedMinutes?.ToString(CultureInfo.InvariantCulture) ?? "global";
        foreach (var option in options)
        {
            var item = new ComboBoxItem { Content = option.Item2, Tag = option.Item1 };
            IdleSelector.Items.Add(item);
            if (option.Item1 == selectedTag) IdleSelector.SelectedItem = item;
        }

        // Category selector
        bool en = LocalizationManager.IsEnglish;
        string autoCat = AppCategoryCatalog.Resolve(_appId, displayName, null);
        string autoLabel = en
            ? $"Auto ({AppCategoryCatalog.GetDisplayName(autoCat, true)})"
            : $"自动识别（{AppCategoryCatalog.GetDisplayName(autoCat, false)}）";
        string? customCat = _controller.GetAppCategoryOverride(_appId);
        var autoItem = new ComboBoxItem { Content = autoLabel, Tag = "auto" };
        CategorySelector.Items.Add(autoItem);
        if (customCat == null) CategorySelector.SelectedItem = autoItem;
        foreach (var cat in AppCategoryCatalog.All)
        {
            var item = new ComboBoxItem { Content = en ? cat.EnName : cat.ZhName, Tag = cat.Id };
            CategorySelector.Items.Add(item);
            if (string.Equals(customCat, cat.Id, StringComparison.OrdinalIgnoreCase))
                CategorySelector.SelectedItem = item;
        }

        // Daily soft limit selector
        int? limitMinutes = _controller.GetAppDailyLimitMinutes(_appId);
        var limitOptions = new[]
        {
            ("none", en ? "No limit" : "不限制"),
            ("30", en ? "30 min / day" : "每天 30 分钟"),
            ("60", en ? "1 hour / day" : "每天 1 小时"),
            ("120", en ? "2 hours / day" : "每天 2 小时"),
            ("180", en ? "3 hours / day" : "每天 3 小时"),
            ("240", en ? "4 hours / day" : "每天 4 小时")
        };
        string selectedLimitTag = limitMinutes?.ToString(CultureInfo.InvariantCulture) ?? "none";
        foreach (var opt in limitOptions)
        {
            var item = new ComboBoxItem { Content = opt.Item2, Tag = opt.Item1 };
            DailyLimitSelector.Items.Add(item);
            if (opt.Item1 == selectedLimitTag) DailyLimitSelector.SelectedItem = item;
        }

        HideAppCheck.IsChecked = _controller.IsAppHidden(_appId);

        DayChartHeading.Text = selectedDate.ToString("M 月 d 日") + " · " + metricName + "时长 · 按小时查看";
        _dayDetailsTitle = displayName + " · " + selectedDate.ToString("M 月 d 日") + "分时明细";
        AutomationProperties.SetName(DayDetailsButton, "查看" + _dayDetailsTitle);
        if (day.HasHourlyDetails)
        {
            var hours = showVisible ? day.AppVisibleHourly : showRawForeground ? day.AppForegroundHourly : day.AppHourly;
            double[] hourly = hours.TryGetValue(_appId, out var appHours) ? appHours : new double[24];
            DayChart.MetricLabel = metricName;
            DayChart.MetricIsLowerBound = showRawForeground && day.HasLegacyActivity;
            DayChart.SetData(Array.Empty<double>(), hourly, Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToArray(),
                showVisible ? day.VisibilityObservedSeconds > 0 : day.HasData, "该日期未记录此指标，不能视为零使用");
            applyHourlyCoverage(DayChart, day, selectedDate);
        }
        else
        {
            DayChartContainer.Visibility = Visibility.Collapsed;
            DayExpiredText.Visibility = Visibility.Visible;
        }

        WeekChartHeading.Text = "最近七天 · " + metricName + "时长";
        _weekDetailsTitle = displayName + " · 近 7 天明细";
        AutomationProperties.SetName(WeekDetailsButton, "查看" + _weekDetailsTitle);
        WeekChart.MetricLabel = metricName;
        WeekChart.MetricIsLowerBound = showRawForeground && days.Any(d => d.HasLegacyActivity);
        double[] values = days.Select(d => d.Apps.Where(a => string.Equals(a.AppId, _appId, StringComparison.OrdinalIgnoreCase)).Sum(AppSeconds)).ToArray();
        WeekChart.SetData(Array.Empty<double>(), values,
            days.Select(d => DateTime.TryParse(d.Date, out var dt) ? dt.ToString("M/d") : d.Date).ToArray(),
            days.Any(d => showVisible ? d.VisibilityObservedSeconds > 0 : d.HasData));
        applyWeekCoverage(WeekChart, days);

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        _ready = true;
    }

    private void OnIconsUpdated()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(OnIconsUpdated)); return; }
        ApplyIcon();
    }

    private void ApplyIcon()
    {
        ImageSource? appIcon = null;
        try { appIcon = _controller.GetAppIcon(_appId ?? "unknown-app"); } catch { }
        if (appIcon != null)
        {
            IconBox.Background = Brushes.Transparent;
            IconBox.Child = new Image { Source = appIcon, Width = 30, Height = 30, Stretch = Stretch.Uniform };
        }
        else if (IconBox.Child == null)
        {
            string color = AppColors[(int)((uint)StableHash(_appId ?? _displayName) % AppColors.Length)];
            IconBox.Background = ThemeManager.LegacyBrush(color);
            IconBox.Child = new TextBlock
            {
                Text = _displayName.Substring(0, Math.Min(_displayName.Length, _displayName[0] <= 127 ? 2 : 1)).ToUpperInvariant(),
                Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void CategorySelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            string tag = (CategorySelector.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
            _controller.SetAppCategoryOverride(_appId, tag == "auto" ? null : tag);
        }
        catch (Exception ex)
        {
            ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message);
        }
    }

    private void DailyLimitSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            string tag = (DailyLimitSelector.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
            _controller.SetAppDailyLimitMinutes(_appId, tag == "none" ? null : int.Parse(tag, CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message);
        }
    }

    private void HideApp_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            _controller.SetAppHidden(_appId, HideAppCheck.IsChecked == true);
        }
        catch (Exception ex)
        {
            ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message);
        }
    }

    private void IdleSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            string tag = (IdleSelector.SelectedItem as ComboBoxItem)?.Tag as string ?? "global";
            _controller.SetAppIdleTimeoutMinutes(_appId, tag == "global" ? null : int.Parse(tag, CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message);
        }
    }

    private void DayDetails_Click(object sender, RoutedEventArgs e)
    {
        try { DayChart.ShowDetails(_dayDetailsTitle); }
        catch (Exception ex) { ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message); }
    }

    private void WeekDetails_Click(object sender, RoutedEventArgs e)
    {
        try { WeekChart.ShowDetails(_weekDetailsTitle); }
        catch (Exception ex) { ThemedDialog.ShowWarning(this, LocalizationManager.Pick("操作未完成", "Action Failed"), ex.Message); }
    }

    private static int StableHash(string value)
    {
        unchecked { int result = 17; foreach (char c in value) result = result * 31 + c; return result; }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
