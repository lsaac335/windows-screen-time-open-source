using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ScreenTime;

public static class ThemeManager
{
    private sealed class WindowTheme { public bool? Dark; public bool Subscribed; }
    private static readonly ConditionalWeakTable<Window, WindowTheme> States = new();
    public static bool IsDark { get; private set; } = true;
    private static readonly Dictionary<string, Brush> Dark = Build(true);
    private static readonly Dictionary<string, Brush> Light = Build(false);

    public static Brush GetBrush(string key) => (IsDark ? Dark : Light).TryGetValue(key, out var brush) ? brush : Brushes.Transparent;
    private static Dictionary<string, Brush> Build(bool dark)
    {
        var result = new Dictionary<string, Brush>(StringComparer.Ordinal);
        static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
        void Add(string key, Brush brush)
        {
            brush.Freeze();
            result.Add(key, brush);
        }
        void Solid(string key, string night, string day) => Add(key, new SolidColorBrush(Parse(dark ? night : day)));
        LinearGradientBrush Linear(string[] night, string[] day, bool vertical = false, bool diagonal = false)
        {
            var colors = dark ? night : day;
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = diagonal ? new Point(1, 1) : new Point(vertical ? 0 : 1, vertical ? 1 : 0)
            };
            for (int index = 0; index < colors.Length; index++)
                brush.GradientStops.Add(new GradientStop(Parse(colors[index]), (double)index / (colors.Length - 1)));
            return brush;
        }
        Brush DarkLinearLightSolid(string[] night, string day, bool vertical = true, bool diagonal = false) =>
            dark ? Linear(night, new[] { day, day }, vertical: vertical, diagonal: diagonal) : new SolidColorBrush(Parse(day));

        // === Architectural Neutral Surfaces (Dark R1 Obsidian Graphite / Light L1 Porcelain Studio) ===
        Solid("WindowBackground", "#0A0B0F", "#F2F4F8");
        Solid("CardBackground", "#15171E", "#FFFFFF");
        Solid("CardAltBackground", "#1C1F28", "#F4F6FA");
        Solid("Ink", "#F5F7FA", "#111318");
        Solid("HeroNumber", "#FAFAFC", "#111318");
        Solid("Muted", "#949BA8", "#5E6676");
        Solid("Secondary", "#676E7D", "#8B93A3");
        Solid("Line", "#18FFFFFF", "#E5E9F1");

        // === Preserved Signature Data Bar & Accent Palette ===
        Solid("Accent", "#7C8AFF", "#4F5CE0");
        Solid("AccentFill", "#5B6AF0", "#4F5CE0");
        Solid("AccentSoft", "#287C8AFF", "#EBF0FF");
        Solid("AccentText", "#D6E0FF", "#3B48C4");
        Solid("FocusStroke", "#8F9BFF", "#4F5CE0");
        Solid("ToggleTrack", "#2F3442", "#CBD5E1");
        Solid("OnAccent", "#FFFFFF", "#FFFFFF");

        // === Docked Left Rail Navigation ===
        Add("SidebarBackground", Linear(new[] { "#101217", "#0C0E12" },
                                        new[] { "#F8F9FC", "#F4F6FA" }, vertical: true));
        Solid("SidebarBorder", "#16FFFFFF", "#E1E5EE");
        Solid("SidebarActive", "#247C8AFF", "#EBF0FF");
        Solid("SidebarMuted", "#949BA8", "#5E6676");

        // === Semantic Status ===
        Solid("GlassDepth", "#6004060C", "#120F172A");
        Solid("StatusGood", "#34D399", "#059669");
        Solid("StatusGoodBackground", "#2010B981", "#E8F8F1");
        Solid("StatusGoodBorder", "#5034D399", "#B3E6D1");
        Solid("StatusWarning", "#FBBF24", "#B45309");
        Solid("StatusWarningBackground", "#2B2212", "#FEF3DC");
        Solid("StatusIdleBackground", "#1C1F28", "#EEF1F6");

        // === Charts & Progress Bars ===
        Solid("ChartGrid", "#1B1E28", "#EEF1F6");
        Solid("ChartGuideStroke", "#16FFFFFF", "#140F172A");
        Solid("ChartAxis", "#757D8E", "#7E8799");
        Solid("ChartScreen", "#252832", "#E4E9F2");
        Solid("ChartScreenFill", "#FF252832", "#FFE4E9F2");
        Solid("ChartScreenStroke", "#26FFFFFF", "#FFD2DAE8");
        Solid("ChartForeground", "#7C8AFF", "#4F5CE0");
        Solid("ChartMissing", "#06FFFFFF", "#050F172A");
        Solid("ChartHatch", "#10FFFFFF", "#100F172A");
        Solid("ChartFuture", "#05FFFFFF", "#040F172A");
        Solid("ChartHoverBand", "#147C8AFF", "#104F5CE0");
        Solid("ProgressTrack", "#15FFFFFF", "#EBEEF5");
        Solid("RingTrack", "#262A35", "#E5E9F2");
        Solid("ScreenProgressFill", "#4B5568", "#94A3B8");
        Solid("MetricIconBg", "#14FFFFFF", "#EBEEF5");

        Add("ChartForegroundBrush", Linear(new[] { "#7C8AFF", "#46C6E8" },
                                           new[] { "#4F5CE0", "#0EA5E9" }, vertical: true));
        Add("ProgressBarBrush", Linear(new[] { "#7C8AFF", "#46C6E8" },
                                       new[] { "#4F5CE0", "#0EA5E9" }, vertical: false));
        Add("RingAccent", Linear(new[] { "#7C8AFF", "#5A9BF6", "#46C6E8" },
                                 new[] { "#4F5CE0", "#2B85E8", "#0EA5E9" }, diagonal: true));

        // === Inputs, Overlays & Interactive States ===
        Solid("InputBackground", "#0F1117", "#FFFFFF");
        Solid("Danger", "#F87171", "#DC2626");
        Solid("CaptionHover", "#14FFFFFF", "#0C0F172A");
        Solid("CaptionPressed", "#20FFFFFF", "#140F172A");
        Solid("HoverOverlay", "#10FFFFFF", "#080F172A");
        Solid("PressedOverlay", "#1E000000", "#100F172A");
        Solid("RowHover", "#10FFFFFF", "#70EBF0FF");
        Solid("GlassInset", "#18FFFFFF", "#80FFFFFF");
        Solid("GlassControl", "#191C24", "#FFFFFF");
        Solid("GlassSelection", "#287C8AFF", "#EBF0FF");
        Solid("MainWindowEdgeDepth", "#00000000", "#00000000");

        // === Data Cards, Hero & Header Capsules ===
        Add("GlassBackdrop", Linear(new[] { "#0B0C10", "#08090C" },
                                    new[] { "#F2F4F8", "#ECEFF5" }, vertical: true));
        Add("GlassCard", Linear(new[] { "#16181F", "#12141A" },
                                new[] { "#FFFFFF", "#FFFFFF" }, vertical: true));
        Add("GlassCardEdge", DarkLinearLightSolid(new[] { "#2EFFFFFF", "#10FFFFFF" }, "#DFE4EE", vertical: true));
        Add("GlassEdge", DarkLinearLightSolid(new[] { "#3CFFFFFF", "#18FFFFFF" }, "#D0D8E8", vertical: true));
        Add("CardTopHighlight", Linear(new[] { "#00FFFFFF", "#44DCE6FF", "#00FFFFFF" },
                                       new[] { "#00FFFFFF", "#90FFFFFF", "#00FFFFFF" }, vertical: false));

        Add("LiveCardBackground", DarkLinearLightSolid(new[] { "#1A1D25", "#15171E" }, "#FFFFFF", vertical: true));
        Add("LiveCardBorder", DarkLinearLightSolid(new[] { "#2EFFFFFF", "#12FFFFFF" }, "#E0E5EF", vertical: true));

        Solid("DateCapsuleBackground", "#13151B", "#FFFFFF");
        Solid("DateCapsuleBorder", "#20FFFFFF", "#DDE2EC");
        Solid("MetricToolbarBackground", "#0E1015", "#F1F3F8");
        Solid("MetricToolbarBorder", "#1DFFFFFF", "#E1E5EE");

        Add("GlassHero", Linear(new[] { "#1B1E28", "#14161D" },
                                new[] { "#FFFFFF", "#F9FBFF" }, diagonal: true));
        Add("HeroBorder", DarkLinearLightSolid(new[] { "#5696A8FF", "#18FFFFFF" }, "#CFD8F2", vertical: true));

        var heroAmbient = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.18, 0.0),
            Center = new Point(0.18, 0.0),
            RadiusX = 0.80,
            RadiusY = 0.90
        };
        heroAmbient.GradientStops.Add(new GradientStop(Parse(dark ? "#1E7C8AFF" : "#124F5CE0"), 0.0));
        heroAmbient.GradientStops.Add(new GradientStop(Parse(dark ? "#0846C6E8" : "#050EA5E9"), 0.52));
        heroAmbient.GradientStops.Add(new GradientStop(Parse(dark ? "#0014161D" : "#00FFFFFF"), 1.0));
        Add("HeroAmbient", heroAmbient);

        // === Desktop Widget (Crisp Active Time Plate Silhouette in Dark & Light) ===
        Add("GlassWidget", Linear(new[] { "#14161C", "#0E1015" },
                                  new[] { "#FFFFFF", "#FAFBFD" }, vertical: true));
        Add("WidgetOuterBorder", DarkLinearLightSolid(new[] { "#44FFFFFF", "#18FFFFFF" }, "#D5DCE8", vertical: true));
        Add("WidgetHeroInset", Linear(new[] { "#F220232C", "#EA171920" },
                                      new[] { "#F4F6FB", "#EDF1F8" }, vertical: true));
        Add("WidgetHeroBorder", DarkLinearLightSolid(new[] { "#56FFFFFF", "#307C8AFF", "#1EFFFFFF" }, "#D4DCEB", vertical: true));
        Add("WidgetHeroHighlight", Linear(new[] { "#00FFFFFF", "#55D8E4FF", "#00FFFFFF" },
                                          new[] { "#00FFFFFF", "#90FFFFFF", "#00FFFFFF" }, vertical: false));
        var widgetAmbient = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.18, 0.0),
            Center = new Point(0.18, 0.0),
            RadiusX = 0.78,
            RadiusY = 0.90
        };
        widgetAmbient.GradientStops.Add(new GradientStop(Parse(dark ? "#1E7C8AFF" : "#00FFFFFF"), 0.0));
        widgetAmbient.GradientStops.Add(new GradientStop(Parse(dark ? "#00171920" : "#00FFFFFF"), 1.0));
        Add("WidgetHeroAmbient", widgetAmbient);
        Solid("WidgetSubText", "#D0D5E0", "#4B5565");

        // === App Details 3-KPI Data Blocks ===
        Add("KpiActiveBackground", Linear(new[] { "#287C8AFF", "#1246C6E8" },
                                          new[] { "#F3F6FF", "#EAF0FF" }, diagonal: true));
        Add("KpiActiveBorder", DarkLinearLightSolid(new[] { "#6898A8FF", "#2C46C6E8" }, "#C3D0F7", vertical: true));
        Add("KpiSubBackground", DarkLinearLightSolid(new[] { "#1C1E25", "#17191F" }, "#FFFFFF", vertical: true));
        Add("KpiSubBorder", DarkLinearLightSolid(new[] { "#36FFFFFF", "#14FFFFFF" }, "#DFE4EE", vertical: true));

        return result;
    }

    public static void Apply(Window window, bool dark)
    {
        IsDark = dark;
        PointerGlow.ApplyTheme(dark);
        var state = States.GetValue(window, _ => new WindowTheme());
        if (state.Dark == dark) return;
        state.Dark = dark;
        foreach (var entry in dark ? Dark : Light) window.Resources[entry.Key] = entry.Value;
        var colors = dark ? Dark : Light;
        window.Resources[SystemColors.WindowBrushKey] = colors["CardBackground"];
        window.Resources[SystemColors.WindowTextBrushKey] = colors["Ink"];
        window.Resources[SystemColors.ControlBrushKey] = colors["InputBackground"];
        window.Resources[SystemColors.ControlTextBrushKey] = colors["Ink"];
        window.Resources[SystemColors.HighlightBrushKey] = colors["AccentFill"];
        if (!window.AllowsTransparency)
            window.SetResourceReference(Window.BackgroundProperty, "WindowBackground");
        window.SetResourceReference(Window.ForegroundProperty, "Ink");
        if (!state.Subscribed)
        {
            state.Subscribed = true;
            window.SourceInitialized += (_, _) => ApplyCaption(window, state.Dark ?? true);
        }
        ApplyCaption(window, dark);
        Invalidate(window);
    }
    private static void Invalidate(DependencyObject parent)
    {
        // Detail views also contain palette brushes assigned in code. Update those
        // without rebuilding the dialog or replacing non-theme artwork/brushes.
        List<(DependencyProperty Property, Brush Value)>? changes = null;
        var values = parent.GetLocalValueEnumerator();
        while (values.MoveNext())
        {
            var entry = values.Current;
            if (entry.Value is not Brush current || entry.Property.ReadOnly) continue;
            foreach (string key in Dark.Keys)
                if (ReferenceEquals(current, Dark[key]) || ReferenceEquals(current, Light[key]))
                {
                    Brush target = (IsDark ? Dark : Light)[key];
                    if (!ReferenceEquals(current, target)) (changes ??= new()).Add((entry.Property, target));
                    break;
                }
        }
        if (changes != null) foreach (var change in changes) parent.SetValue(change.Property, change.Value);
        if (parent is UsageChart or ActivityRing) ((UIElement)parent).InvalidateVisual();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) Invalidate(VisualTreeHelper.GetChild(parent, i));
    }
    private static void ApplyCaption(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        try
        {
            int flag = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref flag, sizeof(int));
            var palette = dark ? Dark : Light;
            int ColorRef(string key) { var c = ((SolidColorBrush)palette[key]).Color; return c.R | c.G << 8 | c.B << 16; }
            int caption = ColorRef("WindowBackground"), text = ColorRef("Ink");
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static Brush LegacyBrush(string color)
    {
        string key = color.ToUpperInvariant() switch
        {
            "#F7F8FC" => "WindowBackground", "#FFFFFF" => "CardBackground", "#F0F1F7" => "Line",
            "#5854E8" => "Accent", "#EFEEFF" => "AccentSoft", "#DAD7FD" => "Line", "#E5E8F0" => "Line",
            "#19233E" => "SidebarBackground", "#303B5B" => "SidebarActive", "#8E99B3" => "SidebarMuted",
            "#C56E45" => "StatusWarning", "#318765" => "StatusGood", "#8B91A3" => "Secondary",
            "#FFF0E9" => "StatusWarningBackground", "#EDEFF4" => "StatusIdleBackground", "#EAF6F0" => "StatusGoodBackground",
            "#8E97AA" or "#929AAF" or "#818BA1" or "#717C93" => "Muted",
            "#A8AFBF" or "#9CA4B6" or "#939BB0" or "#C8CAE7" => "Secondary",
            _ => ""
        };
        if (key.Length > 0) return GetBrush(key);
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush;
    }
}
