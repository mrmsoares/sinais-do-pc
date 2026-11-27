using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SinaisDoPC.Core;

namespace SinaisDoPC.App
{
    /// <summary>Gráfico de linha leve com área preenchida e leitura do valor sob o cursor.</summary>
    public sealed class LineChart : FrameworkElement
    {
        double[] _values = new double[0];
        public double Max = 100;
        public bool AutoMax;
        public Color LineColor = Theme.AccentC;
        public int Capacity = 30;
        public Func<double, string> Format = v => Fmt.Pct(v);
        public string[] XLabels; // opcional: rótulo por ponto
        public bool ShowGrid = true;
        double _hoverX = -1;

        public LineChart() { ClipToBounds = true; MouseMove += (s, e) => { _hoverX = e.GetPosition(this).X; InvalidateVisual(); }; MouseLeave += (s, e) => { _hoverX = -1; InvalidateVisual(); }; }

        public void SetValues(double[] v) { _values = v ?? new double[0]; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            double max = Max;
            if (AutoMax) max = Math.Max(1e-9, _values.Length == 0 ? 1 : _values.Max() * 1.15);
            if (ShowGrid)
            {
                var gp = new Pen(Theme.B(Theme.LineC, 140), 1); gp.Freeze();
                for (int i = 1; i <= 3; i++) { double y = Math.Round(h * i / 4) + 0.5; dc.DrawLine(gp, new Point(0, y), new Point(w, y)); }
            }
            int cap = Math.Max(Capacity, _values.Length);
            if (_values.Length < 2) return;
            double step = w / (cap - 1);
            double x0 = w - step * (_values.Length - 1);
            var pts = new Point[_values.Length];
            for (int i = 0; i < _values.Length; i++)
                pts[i] = new Point(x0 + i * step, h - 2 - Math.Max(0, Math.Min(1, _values[i] / max)) * (h - 6));

            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(pts[0], false, false);
                g.PolyLineTo(pts.Skip(1).ToArray(), true, true);
            }
            line.Freeze();
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(pts[0].X, h), true, true);
                g.PolyLineTo(pts.Concat(new[] { new Point(pts[pts.Length - 1].X, h) }).ToArray(), true, true);
            }
            area.Freeze();
            var fill = new LinearGradientBrush(Color.FromArgb(90, LineColor.R, LineColor.G, LineColor.B), Color.FromArgb(0, LineColor.R, LineColor.G, LineColor.B), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
            var pen = new Pen(Theme.B(LineColor), 2) { LineJoin = PenLineJoin.Round }; pen.Freeze();
            dc.DrawGeometry(null, pen, line);

            if (_hoverX >= 0)
            {
                int idx = (int)Math.Round((_hoverX - x0) / step);
                if (idx >= 0 && idx < pts.Length)
                {
                    var p = pts[idx];
                    var vp = new Pen(Theme.B(Theme.Text3C), 1); vp.Freeze();
                    dc.DrawLine(vp, new Point(p.X, 0), new Point(p.X, h));
                    dc.DrawEllipse(Theme.B(LineColor), new Pen(Theme.BgBrush, 2), p, 4, 4);
                    string label = Format(_values[idx]) + (XLabels != null && idx < XLabels.Length ? "  ·  " + XLabels[idx] : "");
                    var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11.5, Theme.Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    double bx = Math.Min(Math.Max(0, p.X - ft.Width / 2 - 6), w - ft.Width - 12);
                    dc.DrawRoundedRectangle(Theme.Card3, new Pen(Theme.Line, 1), new Rect(bx, 2, ft.Width + 12, ft.Height + 6), 6, 6);
                    dc.DrawText(ft, new Point(bx + 6, 5));
                }
            }
        }
    }

    public sealed class TreemapItem
    {
        public string Label;
        public double Value;
        public Color Color;
        public object Tag;
        public string Tooltip;
        public bool Drillable;
    }

    /// <summary>Mapa de armazenamento (treemap "squarified"), com destaque ao passar o mouse e clique para navegar.</summary>
    public sealed class Treemap : FrameworkElement
    {
        List<TreemapItem> _items = new List<TreemapItem>();
        readonly List<KeyValuePair<Rect, TreemapItem>> _rects = new List<KeyValuePair<Rect, TreemapItem>>();
        TreemapItem _hover;
        readonly ToolTip _tip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
        public event Action<TreemapItem> ItemClicked;
        public event Action<TreemapItem> ItemSelected;
        TreemapItem _selected;

        public Treemap()
        {
            ClipToBounds = true;
            ToolTip = _tip;
            ToolTipService.SetInitialShowDelay(this, 200);
            ToolTipService.SetShowDuration(this, 60000);
            Cursor = Cursors.Hand;
            MouseMove += OnMove;
            MouseLeave += (s, e) => { _hover = null; _tip.IsOpen = false; InvalidateVisual(); };
            MouseLeftButtonUp += (s, e) =>
            {
                var it = Hit(e.GetPosition(this));
                if (it == null) return;
                _selected = it;
                ItemSelected?.Invoke(it);
                if (e.ClickCount >= 1 && it.Drillable) ItemClicked?.Invoke(it);
                InvalidateVisual();
            };
            SizeChanged += (s, e) => InvalidateVisual();
        }

        public void SetItems(IEnumerable<TreemapItem> items)
        {
            _items = items.Where(i => i.Value > 0).OrderByDescending(i => i.Value).ToList();
            _selected = null;
            InvalidateVisual();
        }

        TreemapItem Hit(Point p) { foreach (var kv in _rects) if (kv.Key.Contains(p)) return kv.Value; return null; }

        void OnMove(object s, MouseEventArgs e)
        {
            var it = Hit(e.GetPosition(this));
            if (it != _hover)
            {
                _hover = it;
                if (it != null) { _tip.Content = it.Tooltip ?? it.Label; _tip.IsOpen = true; } else _tip.IsOpen = false;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            _rects.Clear();
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (w < 4 || h < 4 || _items.Count == 0) return;
            double total = _items.Sum(i => i.Value);
            var areas = _items.Select(i => i.Value / total * w * h).ToList();
            Squarify(areas, 0, new Rect(0, 0, w, h));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var tf = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var tf2 = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            foreach (var kv in _rects)
            {
                var r = kv.Key; var it = kv.Value;
                var inner = new Rect(r.X + 1.5, r.Y + 1.5, Math.Max(0, r.Width - 3), Math.Max(0, r.Height - 3));
                byte a = (byte)(it == _hover ? 255 : 205);
                var top = Color.FromArgb(a, it.Color.R, it.Color.G, it.Color.B);
                var bottom = Color.FromArgb(a, (byte)(it.Color.R * 0.72), (byte)(it.Color.G * 0.72), (byte)(it.Color.B * 0.72));
                var br = new LinearGradientBrush(top, bottom, 90); br.Freeze();
                Pen border = it == _selected ? new Pen(Brushes.White, 2) : it == _hover ? new Pen(Theme.B(Color.FromArgb(220, 255, 255, 255)), 1.2) : null;
                dc.DrawRoundedRectangle(br, border, inner, 5, 5);
                if (inner.Width > 54 && inner.Height > 24)
                {
                    var ft = new FormattedText(it.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 12, Brushes.White, dpi)
                    { MaxTextWidth = inner.Width - 12, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                    dc.DrawText(ft, new Point(inner.X + 6, inner.Y + 5));
                    if (inner.Height > 42)
                    {
                        var f2 = new FormattedText(Fmt.Bytes(it.Value), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf2, 11, Theme.B(Color.FromArgb(210, 255, 255, 255)), dpi)
                        { MaxTextWidth = inner.Width - 12, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                        dc.DrawText(f2, new Point(inner.X + 6, inner.Y + 22));
                    }
                }
            }
        }

        // Algoritmo "squarified" (Bruls, Huizing e van Wijk).
        void Squarify(List<double> areas, int start, Rect rect)
        {
            while (start < areas.Count && rect.Width > 0.5 && rect.Height > 0.5)
            {
                double side = Math.Min(rect.Width, rect.Height);
                int end = start;
                double sum = 0, worst = double.MaxValue;
                while (end < areas.Count)
                {
                    double ns = sum + areas[end];
                    double nw = Worst(areas, start, end, ns, side);
                    if (nw > worst) break;
                    worst = nw; sum = ns; end++;
                }
                if (end == start) { end = start + 1; sum = areas[start]; }
                bool horizontal = rect.Width >= rect.Height;
                double thick = sum / side;
                double offset = 0;
                for (int i = start; i < end; i++)
                {
                    double len = areas[i] / thick;
                    Rect r = horizontal ? new Rect(rect.X, rect.Y + offset, thick, len) : new Rect(rect.X + offset, rect.Y, len, thick);
                    _rects.Add(new KeyValuePair<Rect, TreemapItem>(r, _items[i]));
                    offset += len;
                }
                rect = horizontal ? new Rect(rect.X + thick, rect.Y, Math.Max(0, rect.Width - thick), rect.Height)
                                  : new Rect(rect.X, rect.Y + thick, rect.Width, Math.Max(0, rect.Height - thick));
                start = end;
            }
        }

        static double Worst(List<double> a, int s, int e, double sum, double side)
        {
            double max = 0, min = double.MaxValue;
            for (int i = s; i <= e; i++) { max = Math.Max(max, a[i]); min = Math.Min(min, a[i]); }
            double s2 = sum * sum, w2 = side * side;
            return Math.Max(w2 * max / s2, s2 / (w2 * min));
        }
    }

    /// <summary>Barra empilhada horizontal (composição de um total).</summary>
    public sealed class StackBar : FrameworkElement
    {
        public List<KeyValuePair<double, Color>> Segments = new List<KeyValuePair<double, Color>>();
        public double Total;
        public StackBar() { Height = 14; SizeChanged += (s, e) => InvalidateVisual(); }
        public void Set(IEnumerable<KeyValuePair<double, Color>> seg, double total) { Segments = seg.ToList(); Total = total; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0) return;
            var clip = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
            dc.PushClip(clip);
            dc.DrawRectangle(Theme.Card3, null, new Rect(0, 0, w, h));
            double total = Total > 0 ? Total : Segments.Sum(s => s.Key);
            double x = 0;
            foreach (var s in Segments)
            {
                double sw = total <= 0 ? 0 : s.Key / total * w;
                if (sw <= 0) continue;
                dc.DrawRectangle(Theme.B(s.Value), null, new Rect(x, 0, Math.Max(0, sw - 1), h));
                x += sw;
            }
            dc.Pop();
        }
    }

    /// <summary>Gráfico de barras verticais (histórico), com valores positivos e negativos.</summary>
    public sealed class BarChart : FrameworkElement
    {
        double[] _v = new double[0];
        string[] _labels = new string[0];
        public Color Positive = Theme.OrangeC, Negative = Theme.GreenC;
        public Func<double, string> Format = v => Fmt.Bytes(v);
        int _hover = -1;
        readonly ToolTip _tip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

        public BarChart()
        {
            ToolTip = _tip;
            ToolTipService.SetInitialShowDelay(this, 100);
            MouseMove += (s, e) =>
            {
                int i = _v.Length == 0 ? -1 : (int)(e.GetPosition(this).X / Math.Max(1, ActualWidth) * _v.Length);
                if (i != _hover) { _hover = i; if (i >= 0 && i < _v.Length) { _tip.Content = (_labels.Length > i ? _labels[i] + ": " : "") + Format(_v[i]); _tip.IsOpen = true; } InvalidateVisual(); }
            };
            MouseLeave += (s, e) => { _hover = -1; _tip.IsOpen = false; InvalidateVisual(); };
        }

        public void Set(double[] v, string[] labels) { _v = v ?? new double[0]; _labels = labels ?? new string[0]; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (_v.Length == 0 || w <= 0) return;
            double max = Math.Max(1, _v.Select(Math.Abs).Max());
            bool hasNeg = _v.Any(x => x < 0);
            double zero = hasNeg ? h / 2 : h - 1;
            double bw = w / _v.Length;
            var zp = new Pen(Theme.Line, 1); zp.Freeze();
            dc.DrawLine(zp, new Point(0, zero + 0.5), new Point(w, zero + 0.5));
            for (int i = 0; i < _v.Length; i++)
            {
                double frac = _v[i] / max;
                double bh = Math.Abs(frac) * (hasNeg ? h / 2 - 2 : h - 4);
                var c = _v[i] >= 0 ? Positive : Negative;
                var br = Theme.B(c, (byte)(i == _hover ? 255 : 190));
                var r = _v[i] >= 0 ? new Rect(i * bw + bw * 0.15, zero - bh, bw * 0.7, bh) : new Rect(i * bw + bw * 0.15, zero, bw * 0.7, bh);
                if (r.Height > 0.5) dc.DrawRoundedRectangle(br, null, r, 2, 2);
            }
        }
    }

    /// <summary>Anel de progresso com número central.</summary>
    public sealed class Ring : FrameworkElement
    {
        double _pct;
        public Color Color = Theme.AccentC;
        public double Thickness = 8;
        public string Center = "";
        public string Sub = "";
        public void Set(double pct, Color c, string center, string sub) { _pct = pct; Color = c; Center = center; Sub = sub; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double s = Math.Min(ActualWidth, ActualHeight);
            if (s <= 0) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            double r = s / 2 - Thickness / 2 - 1;
            var bg = new Pen(Theme.Card3, Thickness); bg.Freeze();
            dc.DrawEllipse(null, bg, c, r, r);
            double frac = Math.Max(0, Math.Min(0.9999, _pct / 100));
            if (frac > 0.001)
            {
                double a = frac * 2 * Math.PI;
                var start = new Point(c.X, c.Y - r);
                var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(start, false, false);
                    ctx.ArcTo(end, new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, true);
                }
                g.Freeze();
                var pen = new Pen(Theme.B(Color), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                pen.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ft = new FormattedText(Center, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Theme.FontDisplay, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), s * 0.22, Theme.Text, dpi);
            dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2 - (Sub.Length > 0 ? s * 0.06 : 0)));
            if (Sub.Length > 0)
            {
                var f2 = new FormattedText(Sub, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(9, s * 0.09), Theme.Text2, dpi);
                dc.DrawText(f2, new Point(c.X - f2.Width / 2, c.Y + ft.Height / 2 - s * 0.05));
            }
        }
    }
}
