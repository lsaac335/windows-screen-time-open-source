using System;
using System.Collections.Generic;

namespace ScreenTime;

/// <summary>
/// Built-in bilingual (Simplified Chinese / English) localization manager with instant switching.
/// </summary>
public static class LocalizationManager
{
    public static string CurrentLanguage { get; private set; } = "zh-CN";
    public static bool IsEnglish => string.Equals(CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);

    public static event Action? LanguageChanged;

    private static readonly Dictionary<string, (string Zh, string En)> Strings = new(StringComparer.Ordinal)
    {
        ["App_Name"] = ("屏幕时间", "ScreenTime"),
        ["Nav_Overview"] = ("概览", "Overview"),
        ["Nav_Apps"] = ("应用统计", "Apps"),
        ["Nav_Settings"] = ("设置", "Settings"),
        ["Range_Today"] = ("今天", "Today"),
        ["Range_Yesterday"] = ("昨天", "Yesterday"),
        ["Range_Week"] = ("近 7 天", "7 Days"),
        ["Range_Month"] = ("近 30 天", "30 Days"),
        ["Metric_Active"] = ("活跃", "Active"),
        ["Metric_Foreground"] = ("前台", "Foreground"),
        ["Metric_Visible"] = ("可见", "Visible"),
        ["Card_HourlyUsage"] = ("分时使用", "Hourly Usage"),
        ["Card_WeekUsage"] = ("最近七天的使用分布", "Last 7 Days"),
        ["Card_MonthUsage"] = ("最近三十天的使用分布", "Last 30 Days"),
        ["Card_TopApps"] = ("应用排行", "Top Apps"),
        ["Card_CategoryBreakdown"] = ("分类占比", "Categories"),
        ["Card_AllApps"] = ("全部应用", "All Apps"),
        ["Card_AppCompare"] = ("应用使用时长对比", "App Usage Comparison"),
        ["Btn_Details"] = ("明细 ›", "Details ›"),
        ["Btn_All"] = ("全部 ›", "All ›"),
        ["Btn_Pause"] = ("暂停", "Pause"),
        ["Btn_Resume"] = ("继续", "Resume"),
        ["Btn_Start"] = ("开始", "Start"),
        ["Btn_CollapseWidget"] = ("收起为小组件", "Compact Widget"),
        ["Btn_ExportCsv"] = ("导出选定范围 CSV", "Export CSV"),
        ["Btn_ExportDiag"] = ("导出诊断日志包", "Export Diagnostics"),
        ["Btn_Backup"] = ("完整备份 (.zip)", "Backup (.zip)"),
        ["Btn_Restore"] = ("从备份恢复", "Restore Backup"),
        ["Btn_OpenData"] = ("打开数据文件夹 ↗", "Open Data Folder ↗"),
        ["Btn_DeleteRange"] = ("删除选定日期", "Delete Range"),
        ["Btn_DeleteAll"] = ("删除全部记录", "Delete All"),
        ["Btn_Exit"] = ("退出程序", "Exit"),
        ["Dialog_Ok"] = ("好的", "OK"),
        ["Dialog_Confirm"] = ("确定", "Confirm"),
        ["Dialog_Cancel"] = ("取消", "Cancel"),
        ["Dialog_DeleteConfirm"] = ("确认删除", "Delete"),
        ["Tray_Open"] = ("打开屏幕时间", "Open ScreenTime"),
        ["Tray_Widget"] = ("显示小组件", "Show Widget"),
        ["Tray_Background"] = ("隐藏窗口，后台记录", "Run in Background"),
        ["Tray_OpenData"] = ("打开数据文件夹", "Open Data Folder"),
        ["Tray_Exit"] = ("退出", "Exit"),
        ["Tray_Pause"] = ("暂停记录", "Pause Recording"),
        ["Tray_Resume"] = ("恢复记录", "Resume Recording"),
        ["Tray_Start"] = ("开始记录", "Start Recording"),
        ["Settings_Appearance"] = ("外观与常驻", "Appearance & Residency"),
        ["Settings_Tracking"] = ("应用计时", "Activity Tracking"),
        ["Settings_Wellness"] = ("健康提醒与过滤", "Wellness & Filtering"),
        ["Settings_Data"] = ("本地数据与备份", "Local Data & Backup"),
        ["Settings_Language"] = ("界面语言", "Language"),
        ["Settings_PointerGlow"] = ("液态玻璃追光（惯性滑行与折射流光）", "Liquid Glass Pointer Glow (Inertia & Refractive Rim)"),
        ["Settings_PointerGlowHint"] = ("鼠标划过卡片时呈现双层液态折射与棱镜边缘高光，停稳自动休眠零占用。", "Fluid inertia spotlight with dual-layer refraction and prismatic bevel glow; 0% CPU when settled."),
        ["Search_Placeholder"] = ("搜索应用...", "Search apps..."),
        ["Category_All"] = ("全部分类", "All Categories"),
        ["Toast_Refreshed"] = ("已刷新最新统计数据", "Usage data refreshed"),
        ["Toast_CsvExported"] = ("CSV 表格已导出（不含窗口标题或网页内容）", "CSV exported (summary only, no titles)"),
        ["Toast_DiagExported"] = ("诊断日志包已导出（不含使用历史）", "Diagnostics exported (no usage history)"),
        ["Toast_BackupDone"] = ("完整本地数据备份已生成", "Full local backup created"),
        ["Toast_Restored"] = ("备份已恢复，原数据已自动快照留存", "Backup restored (previous data snapshotted)"),
        ["Toast_AppHidden"] = ("已从统计榜单隐藏该应用（原始记录保留）", "App hidden from rankings (raw data kept)"),
        ["Toast_AppUnhidden"] = ("已恢复显示所有隐藏应用", "All hidden apps restored")
    };

    public static void SetLanguage(string language)
    {
        string normalized = AppSettings.IsValidLanguage(language) ? language : "zh-CN";
        if (string.Equals(CurrentLanguage, normalized, StringComparison.OrdinalIgnoreCase)) return;
        CurrentLanguage = normalized;
        LanguageChanged?.Invoke();
    }

    public static string Get(string key)
    {
        if (Strings.TryGetValue(key, out var pair))
            return IsEnglish ? pair.En : pair.Zh;
        return key;
    }

    public static string Pick(string zh, string en) => IsEnglish ? en : zh;
}
