using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ScreenTime;

/// <summary>
/// Liquid Glass pointer illumination for Scheme A glass cards:
/// - Demand-driven spring/inertia gliding (fast specular focus + lagging liquid refraction body)
/// - Dual-layer surface optics (deep cyan-indigo refraction + crisp icy-white specular core)
/// - Prismatic chromatic bevel edge reveal (ice-white -> glacial cyan -> soft indigo)
/// Automatically unsubscribes from CompositionTarget.Rendering when settled for 0% idle CPU.
/// </summary>
public static class PointerGlow
{
    private static readonly List<WeakReference<GlowController>> Controllers = new();
    private static readonly HashSet<GlowController> ActiveAnimations = new();
    private static readonly List<GlowController> StepBuffer = new();
    private static bool _renderingSubscribed;
    private static long _lastFrameTicks;
    private static bool _globalEnabled = true;
    private static bool _darkMode = true;

    public static bool GlobalEnabled => _globalEnabled;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(PointerGlow), new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(double), typeof(PointerGlow), new PropertyMetadata(250.0));

    public static readonly DependencyProperty EdgeRadiusProperty = DependencyProperty.RegisterAttached(
        "EdgeRadius", typeof(double), typeof(PointerGlow), new PropertyMetadata(156.0));

    public static readonly DependencyProperty IntensityProperty = DependencyProperty.RegisterAttached(
        "Intensity", typeof(double), typeof(PointerGlow), new PropertyMetadata(1.0));

    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(GlowController), typeof(PointerGlow), new PropertyMetadata(null));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static double GetRadius(DependencyObject obj) => (double)obj.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject obj, double value) => obj.SetValue(RadiusProperty, value);

    public static double GetEdgeRadius(DependencyObject obj) => (double)obj.GetValue(EdgeRadiusProperty);
    public static void SetEdgeRadius(DependencyObject obj, double value) => obj.SetValue(EdgeRadiusProperty, value);

    public static double GetIntensity(DependencyObject obj) => (double)obj.GetValue(IntensityProperty);
    public static void SetIntensity(DependencyObject obj, double value) => obj.SetValue(IntensityProperty, value);

    public static void SetGlobalEnabled(bool enabled)
    {
        if (_globalEnabled == enabled) return;
        _globalEnabled = enabled;
        ForEachController(c => c.OnGlobalEnabledChanged(enabled));
    }

    public static void ApplyTheme(bool darkMode)
    {
        _darkMode = darkMode;
        ForEachController(c => c.ApplyTheme(darkMode));
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border host) return;
        bool enable = (bool)e.NewValue;
        var existing = (GlowController?)host.GetValue(ControllerProperty);
        if (enable && existing == null)
        {
            var controller = new GlowController(host);
            host.SetValue(ControllerProperty, controller);
            Controllers.Add(new WeakReference<GlowController>(controller));
        }
        else if (!enable && existing != null)
        {
            existing.Detach();
            host.ClearValue(ControllerProperty);
        }
    }

    private static void ForEachController(Action<GlowController> action)
    {
        for (int i = Controllers.Count - 1; i >= 0; i--)
        {
            if (Controllers[i].TryGetTarget(out var controller) && !controller.IsDetached)
                action(controller);
            else
                Controllers.RemoveAt(i);
        }
    }

    private static void Wake(GlowController controller)
    {
        if (ActiveAnimations.Add(controller) && !_renderingSubscribed)
        {
            _lastFrameTicks = Stopwatch.GetTimestamp();
            _renderingSubscribed = true;
            CompositionTarget.Rendering += OnRenderFrame;
        }
    }

    private static void Sleep(GlowController controller)
    {
        if (ActiveAnimations.Remove(controller) && ActiveAnimations.Count == 0 && _renderingSubscribed)
        {
            _renderingSubscribed = false;
            CompositionTarget.Rendering -= OnRenderFrame;
        }
    }

    private static void OnRenderFrame(object? sender, EventArgs e)
    {
        if (ActiveAnimations.Count == 0)
        {
            if (_renderingSubscribed)
            {
                _renderingSubscribed = false;
                CompositionTarget.Rendering -= OnRenderFrame;
            }
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastFrameTicks) / (double)Stopwatch.Frequency;
        _lastFrameTicks = now;
        if (dt <= 0) return;
        if (dt > 0.05) dt = 0.05;

        StepBuffer.Clear();
        foreach (var controller in ActiveAnimations)
            StepBuffer.Add(controller);

        for (int i = 0; i < StepBuffer.Count; i++)
        {
            var controller = StepBuffer[i];
            if (controller.IsDetached || !controller.Step(dt))
                ActiveAnimations.Remove(controller);
        }
        StepBuffer.Clear();

        if (ActiveAnimations.Count == 0 && _renderingSubscribed)
        {
            _renderingSubscribed = false;
            CompositionTarget.Rendering -= OnRenderFrame;
        }
    }

    private sealed class GlowController
    {
        private readonly Border _host;
        private double _intensity = 1.0;
        private double _baseRadius = 250.0;
        private double _specularRadius = 122.0;
        private double _edgeRadius = 156.0;

        // Layer 1: Deep liquid refraction wash (lagging body + leading focal origin)
        private readonly RadialGradientBrush _ambientBrush;
        private readonly GradientStop _ambCore, _ambCyan, _ambIndigo, _ambOut;

        // Layer 2: Crisp curved-glass specular reflection core
        private readonly RadialGradientBrush _specularBrush;
        private readonly GradientStop _specCore, _specMid, _specSoft, _specOut;

        // Layer 3: Prismatic chromatic rim bevel highlight
        private readonly RadialGradientBrush _edgeBrush;
        private readonly GradientStop _edgeCore, _edgeCyan, _edgeViolet, _edgeTail, _edgeOut;

        private Border? _ambientOverlay;
        private Border? _specularOverlay;
        private Border? _edgeOverlay;
        private bool _attachedVisuals;

        // Smooth inertial physics state
        private Point _targetPos = new(-1000, -1000);
        private Point _fastPos = new(-1000, -1000);
        private Point _slowPos = new(-1000, -1000);
        private double _opacity;
        private double _targetOpacity;
        private double _stretch;

        public bool IsDetached { get; private set; }

        public GlowController(Border host)
        {
            _host = host;

            _ambCore = new GradientStop(Colors.Transparent, 0.00);
            _ambCyan = new GradientStop(Colors.Transparent, 0.34);
            _ambIndigo = new GradientStop(Colors.Transparent, 0.68);
            _ambOut = new GradientStop(Colors.Transparent, 1.00);
            _ambientBrush = new RadialGradientBrush(new GradientStopCollection { _ambCore, _ambCyan, _ambIndigo, _ambOut })
            {
                MappingMode = BrushMappingMode.Absolute,
                RadiusX = _baseRadius,
                RadiusY = _baseRadius,
                Center = _slowPos,
                GradientOrigin = _fastPos
            };

            _specCore = new GradientStop(Colors.Transparent, 0.00);
            _specMid = new GradientStop(Colors.Transparent, 0.34);
            _specSoft = new GradientStop(Colors.Transparent, 0.72);
            _specOut = new GradientStop(Colors.Transparent, 1.00);
            _specularBrush = new RadialGradientBrush(new GradientStopCollection { _specCore, _specMid, _specSoft, _specOut })
            {
                MappingMode = BrushMappingMode.Absolute,
                RadiusX = _specularRadius,
                RadiusY = _specularRadius,
                Center = _fastPos,
                GradientOrigin = _fastPos
            };

            _edgeCore = new GradientStop(Colors.Transparent, 0.00);
            _edgeCyan = new GradientStop(Colors.Transparent, 0.24);
            _edgeViolet = new GradientStop(Colors.Transparent, 0.54);
            _edgeTail = new GradientStop(Colors.Transparent, 0.82);
            _edgeOut = new GradientStop(Colors.Transparent, 1.00);
            _edgeBrush = new RadialGradientBrush(new GradientStopCollection { _edgeCore, _edgeCyan, _edgeViolet, _edgeTail, _edgeOut })
            {
                MappingMode = BrushMappingMode.Absolute,
                RadiusX = _edgeRadius,
                RadiusY = _edgeRadius,
                Center = _fastPos,
                GradientOrigin = _fastPos
            };

            ApplyTheme(_darkMode);

            if (host.IsLoaded)
                EnsureVisuals();
            else
                host.Loaded += OnHostLoaded;

            host.Unloaded += OnHostUnloaded;
            host.MouseEnter += OnMouseEnter;
            host.PreviewMouseMove += OnPreviewMouseMove;
            host.MouseLeave += OnMouseLeave;
        }

        private void OnHostLoaded(object sender, RoutedEventArgs e)
        {
            _host.Loaded -= OnHostLoaded;
            if (!IsDetached) EnsureVisuals();
        }

        private void OnHostUnloaded(object sender, RoutedEventArgs e)
        {
            _targetOpacity = 0;
            _opacity = 0;
            _stretch = 0;
            ApplyOpacity(0);
            Sleep(this);
        }

        private void EnsureVisuals()
        {
            if (_attachedVisuals || IsDetached) return;
            _attachedVisuals = true;

            _intensity = Math.Clamp(GetIntensity(_host), 0.4, 1.5);
            _baseRadius = Math.Clamp(GetRadius(_host), 80.0, 600.0);
            _specularRadius = _baseRadius * 0.48;
            _edgeRadius = Math.Clamp(GetEdgeRadius(_host), 50.0, 420.0);

            _ambientBrush.RadiusX = _baseRadius;
            _ambientBrush.RadiusY = _baseRadius;
            _specularBrush.RadiusX = _specularRadius;
            _specularBrush.RadiusY = _specularRadius;
            _edgeBrush.RadiusX = _edgeRadius;
            _edgeBrush.RadiusY = _edgeRadius;
            ApplyTheme(_darkMode);

            var corner = _host.CornerRadius;
            var innerCorner = new CornerRadius(
                Math.Max(0, corner.TopLeft - 1),
                Math.Max(0, corner.TopRight - 1),
                Math.Max(0, corner.BottomRight - 1),
                Math.Max(0, corner.BottomLeft - 1));

            _ambientOverlay = new Border
            {
                Background = _ambientBrush,
                CornerRadius = innerCorner,
                IsHitTestVisible = false,
                Opacity = 0
            };

            _specularOverlay = new Border
            {
                Background = _specularBrush,
                CornerRadius = innerCorner,
                IsHitTestVisible = false,
                Opacity = 0
            };

            _edgeOverlay = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = _edgeBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = corner,
                Margin = new Thickness(-1),
                IsHitTestVisible = false,
                Opacity = 0
            };
            Panel.SetZIndex(_edgeOverlay, 99);

            var padding = _host.Padding;
            bool hasPadding = padding.Left != 0 || padding.Top != 0 || padding.Right != 0 || padding.Bottom != 0;

            if (!hasPadding && _host.Child is Grid existingGrid)
            {
                int rowSpan = Math.Max(1, existingGrid.RowDefinitions.Count);
                int colSpan = Math.Max(1, existingGrid.ColumnDefinitions.Count);
                SetSpans(_ambientOverlay, rowSpan, colSpan);
                SetSpans(_specularOverlay, rowSpan, colSpan);
                SetSpans(_edgeOverlay, rowSpan, colSpan);
                existingGrid.Children.Insert(0, _ambientOverlay);
                existingGrid.Children.Insert(1, _specularOverlay);
                existingGrid.Children.Add(_edgeOverlay);
            }
            else if (_host.Child != null)
            {
                var originalChild = _host.Child;
                _host.Child = null;
                _host.Padding = new Thickness(0);

                var wrapper = new Grid();
                wrapper.Children.Add(_ambientOverlay);
                wrapper.Children.Add(_specularOverlay);
                wrapper.Children.Add(new Border { Padding = padding, Child = originalChild });
                wrapper.Children.Add(_edgeOverlay);
                _host.Child = wrapper;
            }
        }

        private static void SetSpans(UIElement element, int rowSpan, int colSpan)
        {
            Grid.SetRowSpan(element, rowSpan);
            Grid.SetColumnSpan(element, colSpan);
        }

        public void ApplyTheme(bool darkMode)
        {
            byte Scale(byte alpha) => (byte)Math.Clamp((int)Math.Round(alpha * _intensity), 0, 255);

            if (darkMode)
            {
                // Layer 1: Cool glacial cyan-indigo liquid body
                _ambCore.Color = Color.FromArgb(Scale(28), 146, 178, 255);
                _ambCyan.Color = Color.FromArgb(Scale(16), 86, 192, 242);
                _ambIndigo.Color = Color.FromArgb(Scale(6), 120, 128, 255);
                _ambOut.Color = Color.FromArgb(0, 120, 128, 255);

                // Layer 2: Crisp icy-white specular glass reflection
                _specCore.Color = Color.FromArgb(Scale(24), 236, 245, 255);
                _specMid.Color = Color.FromArgb(Scale(11), 182, 214, 255);
                _specSoft.Color = Color.FromArgb(Scale(3), 132, 154, 255);
                _specOut.Color = Color.FromArgb(0, 132, 154, 255);

                // Layer 3: Prismatic glass bevel catchlight (ice-white -> cyan -> soft violet)
                _edgeCore.Color = Color.FromArgb(Scale(212), 244, 249, 255);
                _edgeCyan.Color = Color.FromArgb(Scale(132), 142, 224, 255);
                _edgeViolet.Color = Color.FromArgb(Scale(58), 144, 136, 255);
                _edgeTail.Color = Color.FromArgb(Scale(14), 118, 130, 255);
                _edgeOut.Color = Color.FromArgb(0, 118, 130, 255);
            }
            else
            {
                // Layer 1: Airy crystalline sapphire-cyan refraction
                _ambCore.Color = Color.FromArgb(Scale(20), 90, 122, 244);
                _ambCyan.Color = Color.FromArgb(Scale(11), 52, 174, 236);
                _ambIndigo.Color = Color.FromArgb(Scale(4), 102, 110, 236);
                _ambOut.Color = Color.FromArgb(0, 102, 110, 236);

                // Layer 2: Glossy white frosted-glass sheen
                _specCore.Color = Color.FromArgb(Scale(92), 255, 255, 255);
                _specMid.Color = Color.FromArgb(Scale(36), 232, 242, 255);
                _specSoft.Color = Color.FromArgb(Scale(8), 120, 146, 242);
                _specOut.Color = Color.FromArgb(0, 120, 146, 242);

                // Layer 3: Crisp liquid bevel edge (white -> ice-blue -> indigo)
                _edgeCore.Color = Color.FromArgb(Scale(226), 255, 255, 255);
                _edgeCyan.Color = Color.FromArgb(Scale(124), 70, 174, 240);
                _edgeViolet.Color = Color.FromArgb(Scale(58), 98, 106, 236);
                _edgeTail.Color = Color.FromArgb(Scale(14), 88, 104, 240);
                _edgeOut.Color = Color.FromArgb(0, 88, 104, 240);
            }
        }

        public void OnGlobalEnabledChanged(bool enabled)
        {
            if (!enabled)
            {
                _targetOpacity = 0;
                if (_opacity > 0.002) Wake(this);
            }
        }

        private void OnMouseEnter(object sender, MouseEventArgs e)
        {
            if (!_globalEnabled || IsDetached) return;
            EnsureVisuals();
            var p = e.GetPosition(_host);
            _targetPos = p;
            if (_opacity < 0.02)
            {
                _fastPos = p;
                _slowPos = p;
                _stretch = 0;
                SyncBrushes();
            }
            _targetOpacity = 1.0;
            Wake(this);
        }

        private void OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!_globalEnabled || IsDetached) return;
            EnsureVisuals();
            var p = e.GetPosition(_host);
            if (_opacity < 0.02 && _targetOpacity < 0.5)
            {
                _fastPos = p;
                _slowPos = p;
                _stretch = 0;
            }
            _targetPos = p;
            _targetOpacity = 1.0;
            Wake(this);
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            _targetOpacity = 0.0;
            if (_opacity > 0.002) Wake(this);
        }

        public bool Step(double dt)
        {
            if (!_attachedVisuals) return false;

            // Smooth exponential damping: fast specular glides nimbly, slow liquid body trails with inertia
            double fastFactor = 1.0 - Math.Exp(-14.5 * dt);
            double slowFactor = 1.0 - Math.Exp(-6.8 * dt);
            double opacityFactor = 1.0 - Math.Exp(-(_targetOpacity > _opacity ? 12.0 : 7.2) * dt);

            _fastPos = new Point(
                _fastPos.X + (_targetPos.X - _fastPos.X) * fastFactor,
                _fastPos.Y + (_targetPos.Y - _fastPos.Y) * fastFactor);

            _slowPos = new Point(
                _slowPos.X + (_fastPos.X - _slowPos.X) * slowFactor,
                _slowPos.Y + (_fastPos.Y - _slowPos.Y) * slowFactor);

            _opacity += (_targetOpacity - _opacity) * opacityFactor;

            double lagDx = _fastPos.X - _slowPos.X;
            double lagDy = _fastPos.Y - _slowPos.Y;
            double lagDist = Math.Sqrt(lagDx * lagDx + lagDy * lagDy);
            double targetStretch = Math.Min(1.0, lagDist / 90.0);
            _stretch += (targetStretch - _stretch) * fastFactor;

            if (_targetOpacity <= 0.0 && _opacity < 0.003)
            {
                _opacity = 0;
                _stretch = 0;
                ApplyOpacity(0);
                return false;
            }

            SyncBrushes();
            ApplyOpacity(_opacity);

            double targetDx = _targetPos.X - _fastPos.X;
            double targetDy = _targetPos.Y - _fastPos.Y;
            bool settled =
                Math.Abs(_targetOpacity - _opacity) < 0.003 &&
                (targetDx * targetDx + targetDy * targetDy) < 0.08 &&
                (lagDx * lagDx + lagDy * lagDy) < 0.08 &&
                _stretch < 0.005;

            if (settled)
            {
                _fastPos = _targetPos;
                _slowPos = _targetPos;
                _opacity = _targetOpacity;
                _stretch = 0;
                SyncBrushes();
                ApplyOpacity(_opacity);
                return false;
            }

            return true;
        }

        private void SyncBrushes()
        {
            // Ambient body expands gently during rapid glide; focal origin leads toward fastPos (clamped inside 0.55*r)
            double ambientR = _baseRadius * (1.0 + _stretch * 0.14);
            double dx = _fastPos.X - _slowPos.X;
            double dy = _fastPos.Y - _slowPos.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double maxOffset = ambientR * 0.52;
            double ox = dx * 0.85;
            double oy = dy * 0.85;
            if (dist > 0.001)
            {
                double len = Math.Sqrt(ox * ox + oy * oy);
                if (len > maxOffset)
                {
                    double s = maxOffset / len;
                    ox *= s;
                    oy *= s;
                }
            }

            _ambientBrush.RadiusX = ambientR;
            _ambientBrush.RadiusY = ambientR;
            _ambientBrush.Center = _slowPos;
            _ambientBrush.GradientOrigin = new Point(_slowPos.X + ox, _slowPos.Y + oy);

            // Specular core glides smoothly with subtle expansion at speed
            double specR = _specularRadius * (1.0 + _stretch * 0.12);
            _specularBrush.RadiusX = specR;
            _specularBrush.RadiusY = specR;
            _specularBrush.Center = _fastPos;
            _specularBrush.GradientOrigin = _fastPos;

            // Prismatic bevel edge sweeps cleanly around rounded border with slight liquid focal lead
            double edgeR = _edgeRadius * (1.0 + _stretch * 0.08);
            var edgeCenter = new Point(_fastPos.X + 1.0, _fastPos.Y + 1.0);
            double edgeMax = edgeR * 0.35;
            double ex = dx * 0.28;
            double ey = dy * 0.28;
            double eLen = Math.Sqrt(ex * ex + ey * ey);
            if (eLen > edgeMax && eLen > 0.001)
            {
                double s = edgeMax / eLen;
                ex *= s;
                ey *= s;
            }
            _edgeBrush.RadiusX = edgeR;
            _edgeBrush.RadiusY = edgeR;
            _edgeBrush.Center = edgeCenter;
            _edgeBrush.GradientOrigin = new Point(edgeCenter.X + ex, edgeCenter.Y + ey);
        }

        private void ApplyOpacity(double value)
        {
            if (_ambientOverlay != null) _ambientOverlay.Opacity = value;
            if (_specularOverlay != null) _specularOverlay.Opacity = value;
            if (_edgeOverlay != null) _edgeOverlay.Opacity = value;
        }

        public void Detach()
        {
            if (IsDetached) return;
            IsDetached = true;
            _host.Loaded -= OnHostLoaded;
            _host.Unloaded -= OnHostUnloaded;
            _host.MouseEnter -= OnMouseEnter;
            _host.PreviewMouseMove -= OnPreviewMouseMove;
            _host.MouseLeave -= OnMouseLeave;
            Sleep(this);
            ApplyOpacity(0);
        }
    }
}
