using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.App
{
    /// <summary>
    /// Ícone da bandeja: mostra o uso do processador em número, com cor verde (até 50%),
    /// amarela (acima de 50% até 80%) ou vermelha (acima de 80%), atualizado a cada amostra (2 s).
    /// </summary>
    public sealed class Tray : IDisposable
    {
        readonly NotifyIcon _icon = new NotifyIcon();
        IntPtr _lastHicon = IntPtr.Zero;
        int _lastValue = -1;
        readonly ToolStripMenuItem _autostart;
        public event Action LeftClick;
        public event Action OpenMain;
        public event Action OpenStorage;
        public event Action Exit;
        public event Action<bool> AutostartToggled;

        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        public Tray(bool autostart)
        {
            var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = new Font("Segoe UI", 9.5f) };
            menu.Items.Add(Item("Abrir painel", () => LeftClick?.Invoke()));
            menu.Items.Add(Item("Abrir o Sinais do PC", () => OpenMain?.Invoke()));
            menu.Items.Add(Item("Analisar armazenamento", () => OpenStorage?.Invoke()));
            menu.Items.Add(new ToolStripSeparator());
            _autostart = Item("Iniciar com o Windows", () => { }) ;
            _autostart.CheckOnClick = true;
            _autostart.Checked = autostart;
            _autostart.CheckedChanged += (s, e) => AutostartToggled?.Invoke(_autostart.Checked);
            menu.Items.Add(_autostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("Sair", () => Exit?.Invoke()));
            foreach (ToolStripItem i in menu.Items) i.ForeColor = Color.FromArgb(231, 236, 244);
            _icon.ContextMenuStrip = menu;
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) LeftClick?.Invoke(); };
            Render(0, true);
            SetText("Sinais do PC: iniciando…");
            _icon.Visible = true;
        }

        static ToolStripMenuItem Item(string text, Action a)
        {
            var i = new ToolStripMenuItem(text);
            i.Click += (s, e) => a();
            i.Padding = new Padding(6, 4, 6, 4);
            return i;
        }

        public void SetAutostartChecked(bool v) { if (_autostart.Checked != v) _autostart.Checked = v; }

        public void Update(Snapshot s)
        {
            int cpu = (int)Math.Round(s.Cpu ?? 0);
            Render(cpu, false);
            var sb = new System.Text.StringBuilder();
            sb.Append("CPU ").Append(s.Cpu.HasValue ? Fmt.Pct(s.Cpu.Value) : "indisponível");
            sb.Append("\nMemória ").Append(Fmt.Pct(s.MemPct)).Append(" (").Append(Fmt.Gb(s.MemUsed)).Append(" de ").Append(Fmt.Gb(s.MemTotal)).Append(" GB)");
            foreach (var d in s.Disks)
            {
                if (d.IsCloudVirtual) continue;
                string line = "\nDisco " + d.Letter + " " + Fmt.Bytes(d.Free) + " livres";
                if (d.ActivePct.HasValue) line += " · atividade " + Fmt.Pct(d.ActivePct.Value);
                if (sb.Length + line.Length > 127) break;
                sb.Append(line);
            }
            SetText(sb.ToString());
        }

        /// <summary>Define a dica com até 127 caracteres (o limite de 63 é só da validação do .NET Framework).</summary>
        void SetText(string text)
        {
            if (text.Length > 127) text = text.Substring(0, 127);
            try
            {
                var t = typeof(NotifyIcon);
                const BindingFlags f = BindingFlags.NonPublic | BindingFlags.Instance;
                t.GetField("text", f).SetValue(_icon, text);
                if ((bool)t.GetField("added", f).GetValue(_icon)) t.GetMethod("UpdateIcon", f).Invoke(_icon, new object[] { true });
            }
            catch { _icon.Text = text.Length > 63 ? text.Substring(0, 63) : text; }
        }

        public void Notify(string title, string text, bool warning)
        {
            try { _icon.ShowBalloonTip(8000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info); }
            catch (Exception ex) { AppLog.Error("notificacao", ex); }
        }

        void Render(int value, bool force)
        {
            value = Math.Max(0, Math.Min(100, value));
            if (!force && value == _lastValue) return;
            _lastValue = value;
            int size;
            try { size = (int)Math.Round(16 * GetDpiForSystem() / 96.0); } catch { size = 16; }
            size = Math.Max(16, Math.Min(64, size));
            // Tons um pouco mais escuros para o número branco ficar legível em qualquer barra de tarefas.
            Color bg = value > 80 ? Color.FromArgb(220, 38, 38) : value > 50 ? Color.FromArgb(202, 138, 4) : Color.FromArgb(22, 163, 74);
            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    float r = size * 0.22f;
                    using (var path = Rounded(new RectangleF(0, 0, size, size), r))
                    using (var br = new SolidBrush(bg))
                        g.FillPath(br, path);
                    string txt = value.ToString();
                    float fs = size * (txt.Length >= 3 ? 0.50f : 0.70f);
                    using (var font = new Font("Segoe UI", fs, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var white = new SolidBrush(Color.White))
                    {
                        var sz = g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic);
                        float scale = Math.Min(1f, (size - 2f) / Math.Max(1f, sz.Width));
                        using (var f2 = new Font("Segoe UI", fs * scale, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel))
                        {
                            var s2 = g.MeasureString(txt, f2, PointF.Empty, StringFormat.GenericTypographic);
                            g.DrawString(txt, f2, white, (size - s2.Width) / 2f, (size - s2.Height) / 2f, StringFormat.GenericTypographic);
                        }
                    }
                }
                IntPtr h = bmp.GetHicon();
                var old = _icon.Icon;
                _icon.Icon = Icon.FromHandle(h);
                if (_lastHicon != IntPtr.Zero) Win32.DestroyIcon(_lastHicon);
                _lastHicon = h;
                old?.Dispose();
            }
        }

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            if (_lastHicon != IntPtr.Zero) Win32.DestroyIcon(_lastHicon);
        }

        sealed class DarkRenderer : ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Color.FromArgb(231, 236, 244); base.OnRenderItemText(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Color.FromArgb(45, 212, 191), 2f))
                {
                    var r = e.ImageRectangle;
                    g.DrawLines(p, new[] { new PointF(r.Left + 3, r.Top + r.Height / 2f), new PointF(r.Left + r.Width / 2.6f, r.Bottom - 4), new PointF(r.Right - 3, r.Top + 4) });
                }
            }
        }

        sealed class DarkColors : ProfessionalColorTable
        {
            static readonly Color Bg = Color.FromArgb(23, 31, 46), Hover = Color.FromArgb(37, 48, 67), Line = Color.FromArgb(44, 56, 77);
            public override Color ToolStripDropDownBackground => Bg;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Bg;
            public override Color CheckBackground => Bg;
            public override Color CheckSelectedBackground => Hover;
            public override Color CheckPressedBackground => Hover;
        }
    }
}
