using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;

namespace SinaisDoPC.App
{
    /// <summary>Monitor de desempenho: processador, memória, GPU, discos e processos em tempo real.</summary>
    public sealed class PerformancePage : PageBase
    {
        public PerformancePage(AppHost h) : base(h) { }
        public override string Key => "performance";
        public override string Title => "Monitor de desempenho";
        public override string Icon => Icons.Pulse;

        IDisposable _detail;
        readonly LineChart _cpu = new LineChart { Height = 150, Capacity = 30 };
        readonly LineChart _mem = new LineChart { Height = 150, Capacity = 30, LineColor = Theme.BlueC };
        readonly TextBlock _cpuBig = Ui.Big("—", 38), _cpuInfo = Ui.Muted(""), _memBig = Ui.Big("—", 38), _memInfo = Ui.Muted("");
        readonly TextBlock _uptime = Ui.Big("—", 22), _commit = Ui.Muted("");
        readonly StackPanel _gpus = new StackPanel(), _disks = new StackPanel(), _procs = new StackPanel();
        string _mode = "mem";

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Monitor de desempenho", "Leituras do Windows a cada 2 segundos. Nada é alterado no sistema."));

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Px(14) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            var cpuCard = Ui.Card(Ui.V(
                Ui.H(Icons.Make(Icons.Cpu, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("Processador", 13, Theme.Text2, FontWeights.SemiBold)),
                Ui.Row((_cpuBig, Ui.Auto), (_cpuInfo.VCenter().M(14, 10, 0, 0), Ui.Star())),
                _cpu.M(0, 8, 0, 0), Ui.Faint("Último minuto · passe o mouse para ver cada leitura").M(0, 4, 0, 0)));
            var memCard = Ui.Card(Ui.V(
                Ui.H(Icons.Make(Icons.Memory, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("Memória RAM", 13, Theme.Text2, FontWeights.SemiBold)),
                Ui.Row((_memBig, Ui.Auto), (_memInfo.VCenter().M(14, 10, 0, 0), Ui.Star())),
                _mem.M(0, 8, 0, 0), _commit.M(0, 4, 0, 0)));
            Grid.SetColumn(cpuCard, 0); Grid.SetColumn(memCard, 2);
            top.Children.Add(cpuCard); top.Children.Add(memCard);
            root.Children.Add(top);

            var mid = new Grid();
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Px(14) });
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            var gpuCard = Ui.Card(Ui.V(Ui.H(Icons.Make(Icons.Gpu, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("GPU", 13, Theme.Text2, FontWeights.SemiBold)).M(0, 0, 0, 10), _gpus,
                Ui.Divider(), Ui.H(Icons.Make(Icons.Clock, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("Ligado desde a última inicialização", 13, Theme.Text2, FontWeights.SemiBold)), _uptime.M(0, 6, 0, 0),
                Ui.Faint("Contador do próprio Windows (GetTickCount64) desde a última inicialização do sistema.", 11.5, true).M(0, 4, 0, 0)));
            var diskCard = Ui.Card(Ui.V(Ui.H(Icons.Make(Icons.Disk, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("Discos", 13, Theme.Text2, FontWeights.SemiBold)).M(0, 0, 0, 10), _disks));
            Grid.SetColumn(gpuCard, 0); Grid.SetColumn(diskCard, 2);
            mid.Children.Add(gpuCard); mid.Children.Add(diskCard);
            root.Children.Add(mid);

            var pills = Ui.H(
                Ui.Pill("Memória", "perfmode", true, () => { _mode = "mem"; Refresh(); }),
                Ui.Pill("Processador", "perfmode", false, () => { _mode = "cpu"; Refresh(); }),
                Ui.Pill("Disco (E/S)", "perfmode", false, () => { _mode = "io"; Refresh(); }),
                Ui.Pill("Gravação", "perfmode", false, () => { _mode = "write"; Refresh(); }));
            root.Children.Add(Ui.Card(Ui.V(
                Ui.H(Icons.Make(Icons.List, Theme.Text2, 16).M(0, 0, 8, 0), Ui.T("Programas que mais consomem (agrupados por executável)", 13, Theme.Text2, FontWeights.SemiBold)).M(0, 0, 0, 10),
                pills, _procs,
                Ui.Faint("Memória = conjunto de trabalho privado. E/S inclui leituras e gravações do processo em disco, rede e dispositivos, conforme os contadores do Windows.", 11.5, true).M(0, 8, 0, 0))));
            return Ui.Scroll(root);
        }

        public override void OnShow()
        {
            _detail = Host.Monitor.RequestDetail();
            Host.Monitor.Sampled += OnSample;
            Refresh();
        }

        public override void OnHide()
        {
            Host.Monitor.Sampled -= OnSample;
            _detail?.Dispose(); _detail = null;
        }

        void OnSample(Snapshot s) => Post(Refresh);

        void Refresh()
        {
            var s = Host.Monitor.Last;
            if (s == null) return;
            if (s.Cpu.HasValue) { _cpuBig.Text = Fmt.Pct(s.Cpu.Value); _cpuBig.Foreground = Theme.B(Theme.UsageColor(s.Cpu.Value)); _cpu.LineColor = Theme.UsageColor(s.Cpu.Value); }
            _cpuInfo.Text = s.LogicalProcessors + " processadores lógicos\nFonte: " + (s.CpuSource ?? "—");
            _cpu.SetValues(Host.Monitor.CpuHistory());
            _memBig.Text = Fmt.Pct(s.MemPct);
            _memInfo.Text = Fmt.Gb(s.MemUsed) + " GB em uso · " + Fmt.Gb(s.MemAvail) + " GB disponíveis\nTotal " + Fmt.Gb(s.MemTotal) + " GB";
            _mem.SetValues(Host.Monitor.MemHistory());
            _commit.Text = "Memória confirmada: " + Fmt.Bytes(s.CommitUsed) + " de " + Fmt.Bytes(s.CommitLimit) + " (RAM + arquivo de paginação)";
            _uptime.Text = Fmt.Duration(s.Uptime);

            _gpus.Children.Clear();
            if (s.Gpus == null || s.Gpus.Count == 0) _gpus.Children.Add(Ui.Muted("Sem dados de GPU disponíveis neste computador."));
            else foreach (var g in s.Gpus)
                {
                    _gpus.Children.Add(Ui.T(g.Name, 14, Theme.Text, FontWeights.SemiBold));
                    var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 10) };
                    row.Children.Add(Stat("Uso", g.Utilization.HasValue ? Fmt.Pct(g.Utilization.Value) : "indisponível"));
                    row.Children.Add(Stat("Temperatura", g.TemperatureC.HasValue ? g.TemperatureC + " °C" : "indisponível"));
                    row.Children.Add(Stat("Memória de vídeo", g.DedicatedUsed.HasValue ? Fmt.Bytes(g.DedicatedUsed.Value) + (g.DedicatedTotal.HasValue ? " de " + Fmt.Bytes(g.DedicatedTotal.Value) : "") : "indisponível"));
                    _gpus.Children.Add(row);
                    if (g.Utilization.HasValue) _gpus.Children.Add(Ui.Meter(g.Utilization.Value, Theme.VioletC, 6));
                    _gpus.Children.Add(Ui.Faint("Uso: contadores \"GPU Engine\" do Windows (motor mais ocupado, como no Gerenciador de Tarefas)." + (g.TemperatureSource != null ? " Temperatura: " + g.TemperatureSource + "." : ""), 11, true).M(0, 6, 0, 8));
                }

            _disks.Children.Clear();
            foreach (var d in s.Disks)
            {
                var name = d.Letter + (string.IsNullOrEmpty(d.Label) ? "" : " · " + d.Label) + "  (" + d.FileSystem + ", " + d.DriveKind.ToLower() + ")";
                _disks.Children.Add(Ui.Row((Ui.T(name, 13.5, Theme.Text, FontWeights.SemiBold), Ui.Star()), (Ui.T(Fmt.Bytes(d.Free) + " livres", 13, Theme.Text2), Ui.Auto)));
                if (d.IsCloudVirtual)
                {
                    _disks.Children.Add(Ui.Muted("Unidade virtual do Google Drive para computador. O Windows informa para ela o espaço do disco local (onde fica o cache), não a cota da conta Google.", 12).M(0, 4, 0, 14));
                    continue;
                }
                var c = d.UsedPct > 90 ? Theme.RedC : d.UsedPct > 80 ? Theme.YellowC : Theme.AccentC;
                _disks.Children.Add(Ui.Meter(d.UsedPct, c, 8).M(0, 8, 0, 6));
                var wp = new WrapPanel { Margin = new Thickness(0, 2, 0, 14) };
                wp.Children.Add(Stat("Capacidade", Fmt.Bytes(d.Total)));
                wp.Children.Add(Stat("Ocupado", Fmt.Bytes(d.Used) + " (" + Fmt.Pct(d.UsedPct) + ")"));
                wp.Children.Add(Stat("Leitura", d.ReadBps.HasValue ? Fmt.Rate(d.ReadBps.Value) : "—"));
                wp.Children.Add(Stat("Gravação", d.WriteBps.HasValue ? Fmt.Rate(d.WriteBps.Value) : "—"));
                wp.Children.Add(Stat("Tempo ativo", d.ActivePct.HasValue ? Fmt.Pct(d.ActivePct.Value) : "—"));
                _disks.Children.Add(wp);
            }

            _procs.Children.Clear();
            if (s.Processes == null) { _procs.Children.Add(Ui.Muted("Coletando a primeira amostra…")); return; }
            IEnumerable<ProcStat> list = _mode switch
            {
                "cpu" => s.Processes.OrderByDescending(p => p.CpuPct),
                "io" => s.Processes.OrderByDescending(p => p.IoBps),
                "write" => s.Processes.OrderByDescending(p => p.WriteBps),
                _ => s.Processes.OrderByDescending(p => p.PrivateBytes),
            };
            var head = Ui.Row((Ui.Faint("Programa"), Ui.Star()), (Ui.Faint("Processos"), Ui.Px(90)), (Ui.Faint("Processador"), Ui.Px(110)), (Ui.Faint("Memória"), Ui.Px(110)), (Ui.Faint("E/S"), Ui.Px(110)), (Ui.Faint("Gravação"), Ui.Px(110)));
            _procs.Children.Add(head.M(0, 6, 0, 6));
            foreach (var p in list.Take(12))
            {
                var r = Ui.Row((Ui.T(p.Name, 13), Ui.Star()), (Ui.T(p.Count.ToString(), 13, Theme.Text2), Ui.Px(90)),
                    (Ui.T(Fmt.Pct(p.CpuPct, 1), 13, _mode == "cpu" ? Theme.Text : Theme.Text2), Ui.Px(110)),
                    (Ui.T(Fmt.Bytes(p.PrivateBytes), 13, _mode == "mem" ? Theme.Text : Theme.Text2), Ui.Px(110)),
                    (Ui.T(Fmt.Rate(p.IoBps), 13, _mode == "io" ? Theme.Text : Theme.Text2), Ui.Px(110)),
                    (Ui.T(Fmt.Rate(p.WriteBps), 13, _mode == "write" ? Theme.Text : Theme.Text2), Ui.Px(110)));
                _procs.Children.Add(new Border { Child = r, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 0, 6) });
            }
        }

        static FrameworkElement Stat(string k, string v) => Ui.V(Ui.Faint(k), Ui.T(v, 14, Theme.Text, FontWeights.SemiBold)).M(0, 0, 24, 6);
    }
}
