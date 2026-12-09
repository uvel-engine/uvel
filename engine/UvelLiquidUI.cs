using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Uvel.WPF
{
    /// <summary>
    /// Uvel Liquid Glass Design System (Apple visionOS / iOS 27 Spatial Fluid Aesthetic).
    /// Provides true refractive multi-stop glass materials, specular rim lighting,
    /// spring-physics controls (DynamicIsland, LiquidToggle, LiquidSegment, LiquidOrb,
    /// LiquidSlider, LiquidWindowBar, LiquidDock), and tactile press feedback.
    /// </summary>
    public static class UvelLiquidUI
    {
        public static Color ParseColor(string hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            string s = hex.Trim();
            if (s.Equals("transparent", StringComparison.OrdinalIgnoreCase))
                return Colors.Transparent;

            if (s.StartsWith("#"))
            {
                string h = s.Substring(1);
                try
                {
                    if (h.Length == 3)
                    {
                        byte r = Convert.ToByte(new string(h[0], 2), 16);
                        byte g = Convert.ToByte(new string(h[1], 2), 16);
                        byte b = Convert.ToByte(new string(h[2], 2), 16);
                        return Color.FromRgb(r, g, b);
                    }
                    if (h.Length == 4)
                    {
                        byte a = Convert.ToByte(new string(h[0], 2), 16);
                        byte r = Convert.ToByte(new string(h[1], 2), 16);
                        byte g = Convert.ToByte(new string(h[2], 2), 16);
                        byte b = Convert.ToByte(new string(h[3], 2), 16);
                        return Color.FromArgb(a, r, g, b);
                    }
                    if (h.Length == 6)
                    {
                        byte r = Convert.ToByte(h.Substring(0, 2), 16);
                        byte g = Convert.ToByte(h.Substring(2, 2), 16);
                        byte b = Convert.ToByte(h.Substring(4, 2), 16);
                        return Color.FromRgb(r, g, b);
                    }
                    if (h.Length == 8)
                    {
                        byte first = Convert.ToByte(h.Substring(0, 2), 16);
                        byte last = Convert.ToByte(h.Substring(6, 2), 16);
                        // Support both CSS #RRGGBBAA (e.g. #FFFFFF1A) and WPF #AARRGGBB (#1AFFFFFF)
                        if (last <= 0x80 && first > 0x80)
                        {
                            byte r = Convert.ToByte(h.Substring(0, 2), 16);
                            byte g = Convert.ToByte(h.Substring(2, 2), 16);
                            byte b = Convert.ToByte(h.Substring(4, 2), 16);
                            return Color.FromArgb(last, r, g, b);
                        }
                        else
                        {
                            byte r = Convert.ToByte(h.Substring(2, 2), 16);
                            byte g = Convert.ToByte(h.Substring(4, 2), 16);
                            byte b = Convert.ToByte(h.Substring(6, 2), 16);
                            return Color.FromArgb(first, r, g, b);
                        }
                    }
                }
                catch { }
            }

            try
            {
                return (Color)ColorConverter.ConvertFromString(s);
            }
            catch
            {
                return fallback;
            }
        }

        public static Brush CreateLiquidSurfaceBrush(Color tint, double opacity = 0.16)
        {
            byte aTop = (byte)Math.Max(0, Math.Min(255, (int)(255 * Math.Min(1.0, opacity * 1.65))));
            byte aMid = (byte)Math.Max(0, Math.Min(255, (int)(255 * opacity)));
            byte aBot = (byte)Math.Max(0, Math.Min(255, (int)(255 * Math.Max(0.04, opacity * 0.72))));

            LinearGradientBrush lgb = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            lgb.GradientStops.Add(new GradientStop(Color.FromArgb(aTop,
                (byte)Math.Min(255, tint.R + 36),
                (byte)Math.Min(255, tint.G + 36),
                (byte)Math.Min(255, tint.B + 40)), 0.0));
            lgb.GradientStops.Add(new GradientStop(Color.FromArgb(aMid, tint.R, tint.G, tint.B), 0.48));
            lgb.GradientStops.Add(new GradientStop(Color.FromArgb(aBot,
                (byte)(tint.R * 0.72),
                (byte)(tint.G * 0.72),
                (byte)(tint.B * 0.80)), 1.0));
            return lgb;
        }

        public static Brush CreateSpecularRimBrush(double topAlpha = 0.46, double bottomAlpha = 0.10)
        {
            byte hi = (byte)Math.Max(0, Math.Min(255, (int)(topAlpha * 255)));
            byte mid = (byte)Math.Max(0, Math.Min(255, (int)(topAlpha * 0.25 * 255)));
            byte lo = (byte)Math.Max(0, Math.Min(255, (int)(bottomAlpha * 255)));

            LinearGradientBrush rim = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.85, 1)
            };
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(hi, 255, 255, 255), 0.0));
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(mid, 255, 255, 255), 0.42));
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(lo, 180, 210, 255), 1.0));
            return rim;
        }

        public static DropShadowEffect CreateSoftElevation(double blur = 32, double depth = 12, byte alpha = 95)
        {
            return new DropShadowEffect
            {
                Color = Color.FromRgb(2, 6, 18),
                BlurRadius = blur,
                ShadowDepth = depth,
                Direction = 270,
                Opacity = alpha / 255.0
            };
        }

        /// <summary>
        /// Attaches Apple iOS 27 tactile spring scale + subtle hover lift to any interactive element.
        /// </summary>
        public static void AttachSpringPress(FrameworkElement element, double hoverScale = 1.02, double pressScale = 0.965)
        {
            if (element == null) return;

            ScaleTransform st = element.RenderTransform as ScaleTransform;
            if (st == null || st.IsFrozen)
            {
                st = new ScaleTransform(1.0, 1.0);
                element.RenderTransform = st;
                element.RenderTransformOrigin = new Point(0.5, 0.5);
            }

            CubicEase springOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            BackEase bounceBack = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

            element.MouseEnter += delegate
            {
                DoubleAnimation anim = new DoubleAnimation(hoverScale, TimeSpan.FromMilliseconds(180)) { EasingFunction = springOut };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };

            element.MouseLeave += delegate
            {
                DoubleAnimation anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = bounceBack };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };

            element.PreviewMouseLeftButtonDown += delegate
            {
                DoubleAnimation anim = new DoubleAnimation(pressScale, TimeSpan.FromMilliseconds(95)) { EasingFunction = springOut };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };

            element.PreviewMouseLeftButtonUp += delegate
            {
                double target = element.IsMouseOver ? hoverScale : 1.0;
                DoubleAnimation anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(260)) { EasingFunction = bounceBack };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            };
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 1. AMBIENT LIQUID AURORA ORB (Breathing glowing blurred backdrop light)
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelLiquidOrb : Canvas
    {
        public UvelLiquidOrb(string colorHex, double size, double blurRadius, double opacity, bool animate)
        {
            Width = size;
            Height = size;
            IsHitTestVisible = false;

            Color c = UvelLiquidUI.ParseColor(colorHex, Color.FromRgb(56, 189, 248));
            RadialGradientBrush rgb = new RadialGradientBrush();
            rgb.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Min(255, (int)(opacity * 255)), c.R, c.G, c.B), 0.0));
            rgb.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Min(255, (int)(opacity * 130)), c.R, c.G, c.B), 0.55));
            rgb.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0));

            Ellipse orb = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = rgb,
                Effect = new BlurEffect { Radius = Math.Max(20, blurRadius) },
                RenderTransformOrigin = new Point(0.5, 0.5)
            };

            TransformGroup tg = new TransformGroup();
            ScaleTransform scale = new ScaleTransform(1.0, 1.0);
            TranslateTransform translate = new TranslateTransform(0, 0);
            tg.Children.Add(scale);
            tg.Children.Add(translate);
            orb.RenderTransform = tg;

            Children.Add(orb);

            if (animate)
            {
                Loaded += delegate
                {
                    SineEase sine = new SineEase { EasingMode = EasingMode.EaseInOut };
                    DoubleAnimation pulse = new DoubleAnimation(0.90, 1.14, TimeSpan.FromSeconds(5.2))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = sine
                    };
                    DoubleAnimation driftX = new DoubleAnimation(-18, 22, TimeSpan.FromSeconds(6.8))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = sine
                    };
                    DoubleAnimation driftY = new DoubleAnimation(-14, 16, TimeSpan.FromSeconds(5.9))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = sine
                    };
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                    translate.BeginAnimation(TranslateTransform.XProperty, driftX);
                    translate.BeginAnimation(TranslateTransform.YProperty, driftY);
                };
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. iOS 27 LIQUID SPRING TOGGLE SWITCH
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelLiquidToggle : Border
    {
        private readonly WpfEngine _engine;
        private readonly Border _track;
        private readonly Border _thumb;
        private readonly TranslateTransform _thumbTranslate;
        private bool _isChecked;
        private readonly Color _activeColor;

        public string OnChangeHandler { get; set; }
        public string BoundVariable { get; set; }

        public bool IsChecked
        {
            get { return _isChecked; }
            set { SetChecked(value, true, false); }
        }

        public UvelLiquidToggle(WpfEngine engine, string controlName, bool initialChecked, string accentHex, string labelText)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            _activeColor = UvelLiquidUI.ParseColor(accentHex, Color.FromRgb(52, 199, 89)); // Apple iOS Green #34C759
            _isChecked = initialChecked;

            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;

            Grid root = new Grid();
            bool hasLabel = !string.IsNullOrEmpty(labelText);
            if (hasLabel)
            {
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock lbl = new TextBlock
                {
                    Text = labelText,
                    Foreground = new SolidColorBrush(Color.FromRgb(245, 247, 250)),
                    FontSize = 14,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 14, 0)
                };
                Grid.SetColumn(lbl, 0);
                root.Children.Add(lbl);
            }

            _track = new Border
            {
                Width = 52,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                BorderThickness = new Thickness(1),
                BorderBrush = UvelLiquidUI.CreateSpecularRimBrush(0.32, 0.10),
                Padding = new Thickness(3),
                VerticalAlignment = VerticalAlignment.Center
            };

            _thumbTranslate = new TranslateTransform(_isChecked ? 22 : 0, 0);
            _thumb = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _thumbTranslate,
                Background = new LinearGradientBrush(Colors.White, Color.FromRgb(236, 242, 250), 90),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = 0.35
                }
            };

            _track.Child = _thumb;
            if (hasLabel) Grid.SetColumn(_track, 1);
            root.Children.Add(_track);
            Child = root;

            ApplyVisualState(false);

            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                SetChecked(!_isChecked, true, true);
                e.Handled = true;
            };
        }

        public void SetChecked(bool value, bool animate, bool invokeHandler)
        {
            _isChecked = value;
            ApplyVisualState(animate);

            if (_engine != null)
            {
                if (!string.IsNullOrEmpty(Name))
                    _engine.SetVariable(Name + "_checked", _isChecked);
                if (!string.IsNullOrEmpty(BoundVariable))
                    _engine.SetVariable(BoundVariable, _isChecked);
                if (invokeHandler && !string.IsNullOrEmpty(OnChangeHandler))
                    _engine.ExecuteHandler(OnChangeHandler, this);
            }
        }

        private void ApplyVisualState(bool animate)
        {
            Color targetBg = _isChecked
                ? Color.FromArgb(235, _activeColor.R, _activeColor.G, _activeColor.B)
                : Color.FromArgb(65, 148, 163, 184);

            _track.Background = new SolidColorBrush(targetBg);

            double targetX = _isChecked ? 22 : 0;
            if (animate)
            {
                BackEase spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 };
                DoubleAnimation slide = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = spring
                };
                _thumbTranslate.BeginAnimation(TranslateTransform.XProperty, slide);
            }
            else
            {
                _thumbTranslate.X = targetX;
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. iOS 27 SLIDING LIQUID PILL SEGMENTED CONTROL
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelLiquidSegmented : Border
    {
        private readonly WpfEngine _engine;
        private readonly string[] _options;
        private readonly List<TextBlock> _labels = new List<TextBlock>();
        private readonly Border _IndicatorPill;
        private readonly TranslateTransform _pillTranslate;
        private int _selectedIndex;

        public string OnChangeHandler { get; set; }
        public string BoundVariable { get; set; }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { SelectTab(value, true, false); }
        }

        public string SelectedValue
        {
            get { return (_selectedIndex >= 0 && _selectedIndex < _options.Length) ? _options[_selectedIndex] : ""; }
        }

        public UvelLiquidSegmented(WpfEngine engine, string controlName, string optionsCsv, int initialIndex, string accentHex)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;

            string[] raw = (optionsCsv ?? "Overview,Spatial,System").Split(new char[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries);
            _options = new string[Math.Max(1, raw.Length)];
            for (int i = 0; i < _options.Length; i++)
                _options[i] = i < raw.Length ? raw[i].Trim() : "Tab";

            _selectedIndex = Math.Max(0, Math.Min(_options.Length - 1, initialIndex));

            Height = 40;
            CornerRadius = new CornerRadius(20);
            Padding = new Thickness(4);
            Background = UvelLiquidUI.CreateLiquidSurfaceBrush(Color.FromRgb(255, 255, 255), 0.10);
            BorderBrush = UvelLiquidUI.CreateSpecularRimBrush(0.38, 0.12);
            BorderThickness = new Thickness(1);

            Grid outer = new Grid();

            // Sliding refractive capsule indicator
            Canvas indicatorLayer = new Canvas { IsHitTestVisible = false };
            _pillTranslate = new TranslateTransform(0, 0);
            Color pillTint = string.IsNullOrWhiteSpace(accentHex)
                ? Color.FromRgb(255, 255, 255)
                : UvelLiquidUI.ParseColor(accentHex, Color.FromRgb(56, 189, 248));

            _IndicatorPill = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = UvelLiquidUI.CreateLiquidSurfaceBrush(pillTint, string.IsNullOrWhiteSpace(accentHex) ? 0.24 : 0.42),
                BorderBrush = UvelLiquidUI.CreateSpecularRimBrush(0.58, 0.18),
                BorderThickness = new Thickness(1),
                RenderTransform = _pillTranslate,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.28
                }
            };
            indicatorLayer.Children.Add(_IndicatorPill);
            outer.Children.Add(indicatorLayer);

            // Interactive tab cells
            Grid cellsGrid = new Grid();
            for (int i = 0; i < _options.Length; i++)
            {
                cellsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int capturedIdx = i;

                Border hitCell = new Border
                {
                    Background = Brushes.Transparent,
                    CornerRadius = new CornerRadius(16),
                    Cursor = Cursors.Hand
                };
                TextBlock txt = new TextBlock
                {
                    Text = _options[i],
                    FontSize = 13,
                    FontWeight = i == _selectedIndex ? FontWeights.SemiBold : FontWeights.Medium,
                    Foreground = new SolidColorBrush(i == _selectedIndex ? Colors.White : Color.FromArgb(185, 226, 232, 240)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                _labels.Add(txt);
                hitCell.Child = txt;
                hitCell.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    SelectTab(capturedIdx, true, true);
                    e.Handled = true;
                };
                Grid.SetColumn(hitCell, i);
                cellsGrid.Children.Add(hitCell);
            }
            outer.Children.Add(cellsGrid);
            Child = outer;

            SizeChanged += delegate { SyncPillGeometry(false); };
            Loaded += delegate { SyncPillGeometry(false); PublishState(); };
        }

        public void SelectTab(int index, bool animate, bool invokeHandler)
        {
            if (index < 0 || index >= _options.Length) return;
            _selectedIndex = index;

            for (int i = 0; i < _labels.Count; i++)
            {
                _labels[i].FontWeight = (i == _selectedIndex) ? FontWeights.SemiBold : FontWeights.Medium;
                _labels[i].Foreground = new SolidColorBrush(i == _selectedIndex ? Colors.White : Color.FromArgb(180, 226, 232, 240));
            }

            SyncPillGeometry(animate);
            PublishState();

            if (invokeHandler && _engine != null && !string.IsNullOrEmpty(OnChangeHandler))
                _engine.ExecuteHandler(OnChangeHandler, this);
        }

        private void SyncPillGeometry(bool animate)
        {
            double innerW = Math.Max(0, ActualWidth - 8);
            double innerH = Math.Max(0, ActualHeight - 8);
            if (innerW <= 1 || _options.Length == 0) return;

            double segW = innerW / _options.Length;
            _IndicatorPill.Width = segW;
            _IndicatorPill.Height = innerH;

            double targetX = _selectedIndex * segW;
            if (animate)
            {
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                DoubleAnimation slide = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(250))
                {
                    EasingFunction = ease
                };
                _pillTranslate.BeginAnimation(TranslateTransform.XProperty, slide);
            }
            else
            {
                _pillTranslate.X = targetX;
            }
        }

        private void PublishState()
        {
            if (_engine == null) return;
            string val = SelectedValue;
            if (!string.IsNullOrEmpty(Name))
            {
                _engine.SetVariable(Name + "_index", _selectedIndex);
                _engine.SetVariable(Name + "_value", val);
            }
            if (!string.IsNullOrEmpty(BoundVariable))
            {
                _engine.SetVariable(BoundVariable, val);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. DYNAMIC ISLAND CAPSULE (Morphing Apple Live Activity & Toast Capsule)
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelDynamicIsland : Border
    {
        private readonly WpfEngine _engine;
        private readonly TextBlock _iconBlock;
        private readonly TextBlock _titleBlock;
        private readonly TextBlock _detailBlock;
        private readonly Border _liveDot;
        private bool _expanded;
        private DispatcherTimer _collapseTimer;

        public string OnClickHandler { get; set; }

        public UvelDynamicIsland(WpfEngine engine, string controlName, string icon, string title, string detail, string accentHex)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;

            Color accent = UvelLiquidUI.ParseColor(accentHex, Color.FromRgb(56, 189, 248));

            Width = 230;
            Height = 38;
            CornerRadius = new CornerRadius(19);
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            Background = new LinearGradientBrush(Color.FromArgb(238, 8, 10, 18), Color.FromArgb(245, 4, 6, 12), 90);
            BorderBrush = UvelLiquidUI.CreateSpecularRimBrush(0.42, 0.14);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(14, 0, 14, 0);
            Cursor = Cursors.Hand;
            Effect = UvelLiquidUI.CreateSoftElevation(24, 8, 120);

            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _iconBlock = new TextBlock
            {
                Text = string.IsNullOrEmpty(icon) ? "✦" : icon,
                FontSize = 14,
                Foreground = new SolidColorBrush(accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(_iconBlock, 0);
            layout.Children.Add(_iconBlock);

            StackPanel textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _titleBlock = new TextBlock
            {
                Text = string.IsNullOrEmpty(title) ? "Uvel Liquid OS" : title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _detailBlock = new TextBlock
            {
                Text = detail ?? "Spatial fluid engine active · 120Hz",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(190, 148, 163, 184)),
                Visibility = Visibility.Collapsed,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            };
            textCol.Children.Add(_titleBlock);
            textCol.Children.Add(_detailBlock);
            Grid.SetColumn(textCol, 1);
            layout.Children.Add(textCol);

            _liveDot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(_liveDot, 2);
            layout.Children.Add(_liveDot);

            Child = layout;

            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                ToggleExpanded();
                if (_engine != null && !string.IsNullOrEmpty(OnClickHandler))
                    _engine.ExecuteHandler(OnClickHandler, this);
                e.Handled = true;
            };
        }

        public void ShowLiveActivity(string icon, string title, string detail, int autoCollapseMs = 3400)
        {
            if (!string.IsNullOrEmpty(icon)) _iconBlock.Text = icon;
            if (!string.IsNullOrEmpty(title)) _titleBlock.Text = title;
            if (detail != null) _detailBlock.Text = detail;

            Morph(true);

            if (_collapseTimer != null) _collapseTimer.Stop();
            if (autoCollapseMs > 0)
            {
                _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(autoCollapseMs) };
                _collapseTimer.Tick += delegate
                {
                    _collapseTimer.Stop();
                    Morph(false);
                };
                _collapseTimer.Start();
            }
        }

        public void ToggleExpanded()
        {
            Morph(!_expanded);
        }

        private void Morph(bool expand)
        {
            _expanded = expand;
            _detailBlock.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;

            BackEase spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
            DoubleAnimation wAnim = new DoubleAnimation(expand ? 380 : 230, TimeSpan.FromMilliseconds(310)) { EasingFunction = spring };
            DoubleAnimation hAnim = new DoubleAnimation(expand ? 62 : 38, TimeSpan.FromMilliseconds(310)) { EasingFunction = spring };
            CornerRadius = new CornerRadius(expand ? 28 : 19);

            BeginAnimation(WidthProperty, wAnim);
            BeginAnimation(HeightProperty, hAnim);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 5. iOS 27 THICK TACTILE LIQUID CAPSULE SLIDER (Volume / Brightness Bar)
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelLiquidSlider : Border
    {
        private readonly WpfEngine _engine;
        private readonly Border _fillBar;
        private readonly TextBlock _valueLabel;
        private double _min;
        private double _max;
        private double _value;
        private bool _dragging;

        public string OnChangeHandler { get; set; }
        public string BoundVariable { get; set; }

        public double Value
        {
            get { return _value; }
            set { SetSliderValue(value, false); }
        }

        public UvelLiquidSlider(WpfEngine engine, string controlName, double min, double max, double initialValue, string icon, string label, string accentHex)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            _min = min;
            _max = max > min ? max : min + 100;
            _value = Math.Max(_min, Math.Min(_max, initialValue));

            Color accent = UvelLiquidUI.ParseColor(accentHex, Color.FromRgb(255, 255, 255));

            Height = 46;
            CornerRadius = new CornerRadius(23);
            Background = UvelLiquidUI.CreateLiquidSurfaceBrush(Color.FromRgb(255, 255, 255), 0.11);
            BorderBrush = UvelLiquidUI.CreateSpecularRimBrush(0.36, 0.10);
            BorderThickness = new Thickness(1);
            ClipToBounds = true;
            Cursor = Cursors.Hand;

            Grid root = new Grid();

            _fillBar = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(22),
                Background = new LinearGradientBrush(
                    Color.FromArgb(205, accent.R, accent.G, accent.B),
                    Color.FromArgb(145, accent.R, accent.G, accent.B),
                    0.0)
            };
            root.Children.Add(_fillBar);

            Grid overlay = new Grid { Margin = new Thickness(16, 0, 16, 0), IsHitTestVisible = false };
            overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock iconTxt = new TextBlock
            {
                Text = string.IsNullOrEmpty(icon) ? "☀" : icon,
                FontSize = 15,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(iconTxt, 0);
            overlay.Children.Add(iconTxt);

            TextBlock titleTxt = new TextBlock
            {
                Text = label ?? "",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(titleTxt, 1);
            overlay.Children.Add(titleTxt);

            _valueLabel = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_valueLabel, 2);
            overlay.Children.Add(_valueLabel);

            root.Children.Add(overlay);
            Child = root;

            SizeChanged += delegate { UpdateVisualFill(); };
            Loaded += delegate { UpdateVisualFill(); PublishValue(); };

            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _dragging = true;
                CaptureMouse();
                UpdateFromPoint(e.GetPosition(this).X);
                e.Handled = true;
            };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragging)
                {
                    UpdateFromPoint(e.GetPosition(this).X);
                }
            };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragging)
                {
                    _dragging = false;
                    ReleaseMouseCapture();
                    e.Handled = true;
                }
            };
        }

        private void UpdateFromPoint(double x)
        {
            if (ActualWidth <= 1) return;
            double ratio = Math.Max(0.0, Math.Min(1.0, x / ActualWidth));
            double next = _min + ratio * (_max - _min);
            SetSliderValue(Math.Round(next), true);
        }

        public void SetSliderValue(double val, bool invokeHandler)
        {
            _value = Math.Max(_min, Math.Min(_max, val));
            UpdateVisualFill();
            PublishValue();
            if (invokeHandler && _engine != null && !string.IsNullOrEmpty(OnChangeHandler))
                _engine.ExecuteHandler(OnChangeHandler, this);
        }

        private void UpdateVisualFill()
        {
            double ratio = (_max > _min) ? (_value - _min) / (_max - _min) : 0;
            _fillBar.Width = Math.Max(0, ActualWidth * ratio);
            int pct = (int)Math.Round(ratio * 100);
            _valueLabel.Text = pct.ToString(CultureInfo.InvariantCulture) + "%";
        }

        private void PublishValue()
        {
            if (_engine == null) return;
            int intVal = (int)Math.Round(_value);
            if (!string.IsNullOrEmpty(Name))
                _engine.SetVariable(Name + "_value", intVal);
            if (!string.IsNullOrEmpty(BoundVariable))
                _engine.SetVariable(BoundVariable, intVal);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 6. APPLE CHROMELESS WINDOW BAR (Traffic Lights + DragMove + Dynamic Island Slot)
    // ═══════════════════════════════════════════════════════════════════════════
    public class UvelLiquidWindowBar : Border
    {
        public UvelLiquidWindowBar(WpfEngine engine, string controlName, string title, string subtitle, bool showTrafficLights)
        {
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;

            Height = 52;
            Padding = new Thickness(18, 0, 18, 0);
            Background = Brushes.Transparent;

            Grid bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (showTrafficLights)
            {
                StackPanel lights = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 16, 0)
                };

                lights.Children.Add(CreateTrafficDot(Color.FromRgb(255, 95, 87), "×", delegate(Window w) { if (w != null) w.Close(); }));
                lights.Children.Add(CreateTrafficDot(Color.FromRgb(254, 188, 46), "–", delegate(Window w) { if (w != null) w.WindowState = WindowState.Minimized; }));
                lights.Children.Add(CreateTrafficDot(Color.FromRgb(40, 200, 64), "+", delegate(Window w)
                {
                    if (w != null)
                        w.WindowState = (w.WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
                }));

                Grid.SetColumn(lights, 0);
                bar.Children.Add(lights);
            }

            StackPanel titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(new TextBlock
            {
                Text = title ?? "",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(235, 248, 250, 252)),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                titleStack.Children.Add(new TextBlock
                {
                    Text = "  ·  " + subtitle,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromArgb(145, 203, 213, 225)),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            Grid.SetColumn(titleStack, 1);
            bar.Children.Add(titleStack);

            Child = bar;

            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                Window win = Window.GetWindow(this);
                if (win == null) return;
                if (e.ClickCount == 2)
                {
                    win.WindowState = (win.WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
                }
                else
                {
                    try { win.DragMove(); } catch { }
                }
            };
        }

        private UIElement CreateTrafficDot(Color fill, string glyph, Action<Window> action)
        {
            Border dot = new Border
            {
                Width = 13,
                Height = 13,
                CornerRadius = new CornerRadius(6.5),
                Background = new SolidColorBrush(fill),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
                BorderThickness = new Thickness(0.5),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand
            };
            TextBlock sym = new TextBlock
            {
                Text = glyph,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(190, 25, 25, 25)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            dot.Child = sym;
            dot.MouseEnter += delegate { sym.Visibility = Visibility.Visible; };
            dot.MouseLeave += delegate { sym.Visibility = Visibility.Collapsed; };
            dot.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            dot.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                action(Window.GetWindow(dot));
                e.Handled = true;
            };
            return dot;
        }
    }
}
