using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SinaisDoPC.Core;

namespace SinaisDoPC.App
{
    /// <summary>Fábrica de elementos visuais consistentes com o tema.</summary>
    public static class Ui
    {
        public static TextBlock T(string text, double size = 13, Brush color = null, FontWeight? weight = null, bool wrap = false)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = color ?? Theme.Text,
                FontWeight = weight ?? FontWeights.Normal,
                FontFamily = size >= 20 ? Theme.FontDisplay : Theme.Font,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            };
        }

        public static TextBlock H1(string text) => T(text, 24, Theme.Text, FontWeights.SemiBold);
        public static TextBlock H2(string text) => T(text, 16, Theme.Text, FontWeights.SemiBold);
        public static TextBlock Muted(string text, double size = 12.5, bool wrap = true) => T(text, size, Theme.Text2, null, wrap);
        public static TextBlock Faint(string text, double size = 11.5, bool wrap = false) => T(text, size, Theme.Text3, null, wrap);
        public static TextBlock Big(string text, double size = 30, Brush color = null) => T(text, size, color ?? Theme.Text, FontWeights.SemiBold);

        public static Border Card(UIElement child, double pad = 18, Brush bg = null)
        {
            return new Border
            {
                Background = bg ?? Theme.Card,
                BorderBrush = Theme.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(pad),
                Child = child,
                Margin = new Thickness(0, 0, 0, 14),
            };
        }

        public static StackPanel V(params UIElement[] items)
        {
            var s = new StackPanel();
            foreach (var i in items) if (i != null) s.Children.Add(i);
            return s;
        }

        public static StackPanel H(params UIElement[] items)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) if (i != null) s.Children.Add(i);
            return s;
        }

        public static T M<T>(this T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static T M<T>(this T e, double all) where T : FrameworkElement { e.Margin = new Thickness(all); return e; }
        public static T Tip<T>(this T e, string tip) where T : FrameworkElement { e.ToolTip = tip; ToolTipService.SetInitialShowDelay(e, 250); return e; }
        public static T VCenter<T>(this T e) where T : FrameworkElement { e.VerticalAlignment = VerticalAlignment.Center; return e; }
        public static T Right<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Right; return e; }

        public static Button Btn(string text, Action onClick, string icon = null, string style = "Btn")
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null)
            {
                var fg = style == "BtnPrimary" ? (Brush)Theme.B(Theme.C("#04201C")) : Theme.Text;
                content.Children.Add(Icons.Make(icon, fg, 15).M(0, 0, text.Length > 0 ? 7 : 0, 0));
            }
            if (text.Length > 0) content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = content, Style = (Style)Application.Current.FindResource(style) };
            System.Windows.Automation.AutomationProperties.SetName(b, text.Length > 0 ? text : (icon ?? "botão"));
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        public static Button Primary(string text, Action onClick, string icon = null) => Btn(text, onClick, icon, "BtnPrimary");
        public static Button Ghost(string text, Action onClick, string icon = null) => Btn(text, onClick, icon, "BtnGhost");
        public static Button Danger(string text, Action onClick, string icon = null) => Btn(text, onClick, icon, "BtnDanger");

        public static CheckBox Switch(string text, bool value, Action<bool> changed)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Style = (Style)Application.Current.FindResource("Switch") };
            c.Checked += (s, e) => changed(true);
            c.Unchecked += (s, e) => changed(false);
            return c;
        }

        public static RadioButton Pill(string text, string group, bool isChecked, Action onChecked)
        {
            var r = new RadioButton { Content = text, GroupName = group, IsChecked = isChecked, Style = (Style)Application.Current.FindResource("Pill") };
            System.Windows.Automation.AutomationProperties.SetName(r, text);
            r.Checked += (s, e) => onChecked();
            return r;
        }

        public static Border Badge(string text, Color c)
        {
            return new Border
            {
                Background = Theme.B(c, 38),
                BorderBrush = Theme.B(c, 90),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                Child = T(text, 11.5, Theme.B(c), FontWeights.SemiBold),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
        }

        public static Border Dot(Color c, double size = 9) => new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.B(c), VerticalAlignment = VerticalAlignment.Center };

        public static Border Divider() => new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(0, 10, 0, 10) };

        /// <summary>Barra de progresso fina e arredondada, com transição suave.</summary>
        public static Grid Meter(double pct, Color color, double height = 7)
        {
            var g = new Grid { Height = height };
            g.Children.Add(new Border { Background = Theme.Card3, CornerRadius = new CornerRadius(height / 2) });
            var fill = new Border { Background = Theme.B(color), CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left };
            g.Children.Add(fill);
            g.Tag = fill;
            g.SizeChanged += (s, e) => SetMeter(g, (double)(fill.Tag ?? pct), null);
            fill.Tag = pct;
            return g;
        }

        public static void SetMeter(Grid meter, double pct, Color? color)
        {
            var fill = (Border)meter.Tag;
            fill.Tag = pct;
            if (color.HasValue) fill.Background = Theme.B(color.Value);
            double w = Math.Max(0, Math.Min(1, pct / 100.0)) * meter.ActualWidth;
            if (double.IsNaN(fill.Width) || fill.Width == 0) { fill.Width = w; return; }
            fill.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(400)) { EasingFunction = new QuadraticEase() });
        }

        public static Grid Row(params (UIElement el, GridLength w)[] cols)
        {
            var g = new Grid();
            for (int i = 0; i < cols.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = cols[i].w });
                Grid.SetColumn(cols[i].el, i);
                g.Children.Add(cols[i].el);
            }
            return g;
        }

        public static GridLength Star(double v = 1) => new GridLength(v, GridUnitType.Star);
        public static GridLength Px(double v) => new GridLength(v);
        public static GridLength Auto => GridLength.Auto;

        public static ScrollViewer Scroll(UIElement content) => new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        public static TextBox Input(string text = "", double width = double.NaN)
        {
            var t = new TextBox { Text = text };
            if (!double.IsNaN(width)) t.Width = width;
            return t;
        }

        /// <summary>Abre o Explorador de Arquivos com o item selecionado (não abre o arquivo).</summary>
        public static void RevealInExplorer(string path)
        {
            try
            {
                if (System.IO.Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
                else Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex) { AppLog.Error("explorer", ex); }
        }

        public static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception ex) { AppLog.Error("abrir", ex); }
        }

        public static void Copy(string text)
        {
            try { Clipboard.SetText(text); } catch (Exception ex) { AppLog.Error("copiar", ex); }
        }

        public static FrameworkElement KeyValue(string key, string value, bool mono = false)
        {
            var g = Row((Faint(key, 12), Px(150)), (T(value ?? "—", 12.5, Theme.Text, null, true), Star()));
            if (mono) ((TextBlock)g.Children[1]).FontFamily = Theme.Mono;
            g.Margin = new Thickness(0, 3, 0, 3);
            return g;
        }

        public static void FadeIn(UIElement e, int ms = 180)
        {
            e.Opacity = 0;
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(ms)));
        }
    }
}
