using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;

namespace SinaisDoPC.App
{
    /// <summary>
    /// Painel compacto: sem moldura, sempre por cima, encostado no canto inferior direito.
    /// Clicar fora ou pressionar Esc o esconde; o aplicativo continua na bandeja.
    /// </summary>
    public sealed class PanelWindow : Window
    {
        readonly AppHost _host;
        IDisposable _detail;
        DateTime _hiddenAt = DateTime.MinValue;

        readonly TextBlock _cpuValue = Ui.Big("—", 30), _cpuSub = Ui.Faint(""), _uptime = Ui.Faint("");
        readonly LineChart _cpuChart = new LineChart { Height = 54, Capacity = 30 };
        readonly TextBlock _memValue = Ui.Big("—", 22), _memSub = Ui.Faint("", 11.5, true);
        readonly Grid _memMeter = Ui.Meter(0, Theme.BlueC);
        readonly StackPanel _gpu = new StackPanel();
        readonly StackPanel _disks = new StackPanel();
        readonly StackPanel _procs = new StackPanel();
        string _procMode = "mem";

        public PanelWindow(AppHost host)
        {
            _host = host;
            Title = "Sinais do PC — painel";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 392;
            SizeToContent = SizeToContent.Height;
            FontFamily = Theme.Font;
            Foreground = Theme.Text;
            ShowActivated = true;

            var root = new Border
            {
                Background = Theme.B(Theme.C("#0E131C")),
                BorderBrush = Theme.B(Theme.C("#2A354A")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 14, 16, 12),
                Margin = new Thickness(14),
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black },
            };
            var s = new StackPanel();
            root.Child = s;
            Content = root;

            // Cabeçalho
            var title = Ui.H(Icons.Make(Icons.Pulse, Theme.Accent, 18).M(0, 0, 8, 0), Ui.T("Sinais do PC", 14, Theme.Text, FontWeights.SemiBold).VCenter());
            var actions = Ui.H(
                Ui.Ghost("", () => { Hide(); _host.ShowMain(null); }, Icons.Window).Tip("Abrir a janela completa"),
                Ui.Ghost("", Hide, Icons.Close).Tip("Esconder (Esc)"));
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(actions, Dock.Right);
            header.Children.Add(actions);
            header.Children.Add(Ui.V(title, _uptime.M(26, 2, 0, 0)));
            s.Children.Add(header);

            // Processador
            s.Children.Add(Section(Icons.Cpu, "Processador", Ui.V(
                Ui.Row((_cpuValue, Ui.Auto), (_cpuSub.VCenter().M(10, 8, 0, 0), Ui.Star())),
                _cpuChart.M(0, 4, 0, 0),
                Ui.Faint("Último minuto").M(0, 2, 0, 0))));

            // Memória
            s.Children.Add(Section(Icons.Memory, "Memória RAM", Ui.V(
                Ui.Row((_memValue, Ui.Auto), (_memSub.VCenter().M(10, 4, 0, 0), Ui.Star())),
                _memMeter.M(0, 8, 0, 0))));

            s.Children.Add(Section(Icons.Gpu, "GPU", _gpu));
            s.Children.Add(Section(Icons.Disk, "Discos", _disks));

            var pills = Ui.H(
                Ui.Pill("Memória", "procmode", true, () => { _procMode = "mem"; Refresh(); }),
                Ui.Pill("Processador", "procmode", false, () => { _procMode = "cpu"; Refresh(); }),
                Ui.Pill("Disco (E/S)", "procmode", false, () => { _procMode = "io"; Refresh(); }));
            s.Children.Add(Section(Icons.List, "Programas que mais consomem", Ui.V(pills.M(0, 0, 0, 4), _procs)));

            var foot = Ui.Faint("Alt+Shift+M mostra ou esconde · Esc fecha").M(0, 4, 0, 0);
            foot.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(foot);

            Deactivated += (o, e) => HidePanel();
            KeyDown += (o, e) => { if (e.Key == Key.Escape) HidePanel(); };
            IsVisibleChanged += (o, e) =>
            {
                if (IsVisible) { _detail = _host.Monitor.RequestDetail(); _host.Monitor.Sampled += OnSample; Refresh(); }
                else { _host.Monitor.Sampled -= OnSample; _detail?.Dispose(); _detail = null; }
            };
            SizeChanged += (o, e) => Place();
        }

        static Border Section(string icon, string title, UIElement body)
        {
            var head = Ui.H(Icons.Make(icon, Theme.Text2, 15).M(0, 0, 7, 0), Ui.T(title, 12, Theme.Text2, FontWeights.SemiBold).VCenter());
            return new Border
            {
                Background = Theme.Card,
                BorderBrush = Theme.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Child = Ui.V(head.M(0, 0, 0, 6), body),
            };
        }

        public void Toggle()
        {
            if (IsVisible) { HidePanel(); return; }
            // O clique no ícone da bandeja chega logo depois de a perda de foco esconder o painel.
            if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 350) return;
            ShowPanel();
        }

        public void ShowPanel()
        {
            Show();
            Place();
            Activate();
            Focus();
            var sb = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
            BeginAnimation(OpacityProperty, sb);
        }

        public void HidePanel()
        {
            if (!IsVisible) return;
            _hiddenAt = DateTime.Now;
            Hide();
        }

        void Place()
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth + 2;
            Top = wa.Bottom - ActualHeight + 2;
            if (Top < wa.Top) Top = wa.Top;
        }

        void OnSample(Snapshot s) => Dispatcher.BeginInvoke(new Action(Refresh));

        void Refresh()
        {
            var s = _host.Monitor.Last;
            if (s == null) return;
            _uptime.Text = "Ligado há " + Fmt.Duration(s.Uptime);
            if (s.Cpu.HasValue)
            {
                _cpuValue.Text = Fmt.Pct(s.Cpu.Value);
                _cpuValue.Foreground = Theme.B(Theme.UsageColor(s.Cpu.Value));
                _cpuChart.LineColor = Theme.UsageColor(s.Cpu.Value);
            }
            else _cpuValue.Text = "indisponível";
            _cpuSub.Text = s.LogicalProcessors + " processadores lógicos";
            _cpuChart.SetValues(_host.Monitor.CpuHistory());

            _memValue.Text = Fmt.Gb(s.MemUsed) + " GB";
            _memSub.Text = "em uso · " + Fmt.Gb(s.MemAvail) + " GB disponíveis de " + Fmt.Gb(s.MemTotal) + " GB (" + Fmt.Pct(s.MemPct) + ")";
            Ui.SetMeter(_memMeter, s.MemPct, s.MemPct > 90 ? Theme.RedC : s.MemPct > 75 ? Theme.YellowC : Theme.BlueC);

            _gpu.Children.Clear();
            if (s.Gpus == null || s.Gpus.Count == 0) _gpu.Children.Add(Ui.Muted("Informações da GPU não disponíveis neste computador."));
            foreach (var g in s.Gpus ?? new List<GpuStat>())
            {
                var parts = new List<string>();
                parts.Add(g.Utilization.HasValue ? "uso " + Fmt.Pct(g.Utilization.Value) : "uso indisponível");
                parts.Add(g.TemperatureC.HasValue ? g.TemperatureC + " °C" : "temperatura indisponível");
                if (g.DedicatedUsed.HasValue) parts.Add("VRAM " + Fmt.Bytes(g.DedicatedUsed.Value) + (g.DedicatedTotal.HasValue ? " de " + Fmt.Bytes(g.DedicatedTotal.Value) : ""));
                _gpu.Children.Add(Ui.T(g.Name, 12.5, Theme.Text, FontWeights.SemiBold));
                _gpu.Children.Add(Ui.Faint(string.Join(" · ", parts), 11.5, true).M(0, 1, 0, 4));
                if (g.Utilization.HasValue) _gpu.Children.Add(Ui.Meter(g.Utilization.Value, Theme.VioletC, 5).M(0, 0, 0, 4));
            }

            _disks.Children.Clear();
            foreach (var d in s.Disks)
            {
                string name = d.Letter + (string.IsNullOrEmpty(d.Label) ? "" : " " + d.Label);
                var top = Ui.Row((Ui.T(name, 12.5, Theme.Text, FontWeights.SemiBold), Ui.Star()),
                                 (Ui.Faint(Fmt.Bytes(d.Free) + " livres de " + Fmt.Bytes(d.Total)), Ui.Auto));
                _disks.Children.Add(top);
                if (d.IsCloudVirtual)
                {
                    _disks.Children.Add(Ui.Faint("Unidade virtual do Google Drive: o espaço mostrado é o do disco local, não o da conta.", 11, true).M(0, 2, 0, 8));
                    continue;
                }
                var color = d.UsedPct > 90 ? Theme.RedC : d.UsedPct > 80 ? Theme.YellowC : Theme.AccentC;
                _disks.Children.Add(Ui.Meter(d.UsedPct, color, 6).M(0, 5, 0, 3));
                string act = "Ocupado " + Fmt.Bytes(d.Used) + " (" + Fmt.Pct(d.UsedPct) + ")";
                if (d.ReadBps.HasValue) act += " · leitura " + Fmt.Rate(d.ReadBps.Value) + " · gravação " + Fmt.Rate(d.WriteBps ?? 0);
                _disks.Children.Add(Ui.Faint(act, 11, true).M(0, 0, 0, 8));
            }

            _procs.Children.Clear();
            if (s.Processes == null) { _procs.Children.Add(Ui.Muted("Coletando…")); return; }
            IEnumerable<ProcStat> top5 = _procMode == "cpu" ? s.Processes.OrderByDescending(p => p.CpuPct)
                : _procMode == "io" ? s.Processes.OrderByDescending(p => p.IoBps)
                : s.Processes.OrderByDescending(p => p.PrivateBytes);
            foreach (var p in top5.Take(5))
            {
                string val = _procMode == "cpu" ? Fmt.Pct(p.CpuPct, 1) : _procMode == "io" ? Fmt.Rate(p.IoBps) : Fmt.Bytes(p.PrivateBytes);
                string name = p.Name + (p.Count > 1 ? "  ×" + p.Count : "");
                _procs.Children.Add(Ui.Row((Ui.T(name, 12.5), Ui.Star()), (Ui.T(val, 12.5, Theme.Text2), Ui.Auto)).M(0, 2, 0, 2));
            }
        }
    }
}
