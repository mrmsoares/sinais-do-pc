using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Safety;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    public sealed class OverviewPage : PageBase
    {
        public OverviewPage(AppHost h) : base(h) { }
        public override string Key => "overview";
        public override string Title => "Visão geral";
        public override string Icon => Icons.Overview;

        readonly Ring _cpu = new Ring { Width = 120, Height = 120 }, _mem = new Ring { Width = 120, Height = 120 };
        readonly StackPanel _disks = new StackPanel(), _insights = new StackPanel(), _alerts = new StackPanel(), _status = new StackPanel();
        readonly TextBlock _uptime = Ui.Muted("");

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Visão geral", "O estado do computador agora e o que mais pesa no armazenamento.",
                Ui.Btn("Perguntar ao assistente", () => Host.Main?.AskAssistant("O que está pesando?"), Icons.Spark),
                Ui.Primary("Analisar armazenamento", () => Host.Main?.Navigate("storage"), Icons.Search)));
            var g = new Grid();
            for (int i = 0; i < 5; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? Ui.Px(14) : Ui.Star(i == 4 ? 2 : 1) });
            var cpuCard = Ui.Card(Ui.V(Ui.T("Processador", 13, Theme.Text2, FontWeights.SemiBold), _cpu.M(0, 10, 0, 0)));
            var memCard = Ui.Card(Ui.V(Ui.T("Memória", 13, Theme.Text2, FontWeights.SemiBold), _mem.M(0, 10, 0, 0)));
            var diskCard = Ui.Card(Ui.V(Ui.T("Armazenamento", 13, Theme.Text2, FontWeights.SemiBold), _disks.M(0, 10, 0, 0)));
            ((FrameworkElement)cpuCard.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((FrameworkElement)memCard.Child).HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(cpuCard, 0); Grid.SetColumn(memCard, 2); Grid.SetColumn(diskCard, 4);
            g.Children.Add(cpuCard); g.Children.Add(memCard); g.Children.Add(diskCard);
            root.Children.Add(g);
            root.Children.Add(_uptime.M(4, -6, 0, 12));
            root.Children.Add(Ui.Card(Ui.V(Ui.H2("O que mais pesa"), _insights.M(0, 8, 0, 0))));
            var g2 = new Grid();
            g2.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            g2.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Px(14) });
            g2.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
            var a = Ui.Card(Ui.V(Ui.H2("Alertas recentes"), _alerts.M(0, 8, 0, 0)));
            var b = Ui.Card(Ui.V(Ui.H2("Segurança e serviços"), _status.M(0, 8, 0, 0)));
            Grid.SetColumn(a, 0); Grid.SetColumn(b, 2);
            g2.Children.Add(a); g2.Children.Add(b);
            root.Children.Add(g2);
            return Ui.Scroll(root);
        }

        public override void OnShow()
        {
            Host.Monitor.Sampled += OnSample;
            Host.Services.Changed += Refresh;
            Refresh();
        }

        public override void OnHide() { Host.Monitor.Sampled -= OnSample; Host.Services.Changed -= Refresh; }
        void OnSample(Snapshot s) => Post(Live);

        void Live()
        {
            var s = Host.Monitor.Last;
            if (s == null) return;
            _cpu.Set(s.Cpu ?? 0, Theme.UsageColor(s.Cpu ?? 0), s.Cpu.HasValue ? Fmt.Pct(s.Cpu.Value) : "—", "uso");
            _mem.Set(s.MemPct, s.MemPct > 90 ? Theme.RedC : s.MemPct > 75 ? Theme.YellowC : Theme.BlueC, Fmt.Pct(s.MemPct), Fmt.Gb(s.MemUsed) + " de " + Fmt.Gb(s.MemTotal) + " GB");
            _uptime.Text = "Ligado há " + Fmt.Duration(s.Uptime) + " · atualizado a cada 2 segundos";
            _disks.Children.Clear();
            foreach (var d in s.Disks.Where(d => !d.IsCloudVirtual))
            {
                var c = d.UsedPct > 90 ? Theme.RedC : d.UsedPct > 80 ? Theme.YellowC : Theme.AccentC;
                _disks.Children.Add(Ui.Row((Ui.T(d.Letter + (string.IsNullOrEmpty(d.Label) ? "" : " " + d.Label), 14, Theme.Text, FontWeights.SemiBold), Ui.Star()), (Ui.Big(Fmt.Bytes(d.Free), 22, Theme.B(c)), Ui.Auto)));
                _disks.Children.Add(Ui.Faint("livres de " + Fmt.Bytes(d.Total) + " (" + Fmt.Pct(100 - d.UsedPct) + ")").Right());
                var session = Host.Storage.Get(d.Letter + "\\");
                if (session != null)
                {
                    var bar = new StackBar { Height = 12 };
                    var cats = session.Result.ByCategory().OrderByDescending(k => k.Value.Alloc).ToList();
                    bar.Set(cats.Select(k => new KeyValuePair<double, Color>(k.Value.Alloc, Theme.CategoryColor(k.Key))), d.Total);
                    _disks.Children.Add(bar.M(0, 8, 0, 4));
                    var legend = new WrapPanel();
                    foreach (var k in cats.Take(5)) legend.Children.Add(Ui.H(Ui.Dot(Theme.CategoryColor(k.Key), 8), Ui.Faint(Names.Of(k.Key) + " " + Fmt.Bytes(k.Value.Alloc), 11).M(5, 0, 12, 0)));
                    _disks.Children.Add(legend);
                }
                else _disks.Children.Add(Ui.Meter(d.UsedPct, c, 8).M(0, 8, 0, 12));
            }
        }

        void Refresh()
        {
            Live();
            _insights.Children.Clear();
            var sessions = Host.Storage.All().Where(x => x.Result.IsVolumeRoot).ToList();
            if (sessions.Count == 0)
            {
                _insights.Children.Add(Ui.Muted("Ainda não há uma análise de armazenamento nesta sessão. A análise é somente leitura e leva de 1 a 5 minutos por unidade."));
                _insights.Children.Add(Ui.Primary("Analisar agora", () => Host.Main?.Navigate("storage"), Icons.Search).M(0, 10, 0, 0));
            }
            foreach (var s in sessions)
            {
                _insights.Children.Add(Ui.T(s.Result.RootPath + " · análise de " + Fmt.Date(s.Result.Finished), 12.5, Theme.Text2).M(0, 0, 0, 6));
                foreach (var rs in s.Result.RuleStats.Where(x => x.Rule != null).Take(8))
                {
                    _insights.Children.Add(Ui.Row(
                        (Ui.H(Ui.Dot(Theme.RiskColor(rs.Rule.Risk)), Ui.T(rs.Rule.Label, 13.5).M(10, 0, 0, 0)), Ui.Star()),
                        (Ui.Faint(Names.Of(rs.Rule.Category)), Ui.Px(260)),
                        (Ui.T(Fmt.Bytes(rs.Alloc), 13.5, Theme.Text, FontWeights.SemiBold), Ui.Px(100))).M(0, 4, 0, 4));
                }
                var unk = s.Result.RuleStats.FirstOrDefault(x => x.Rule == null);
                if (unk != null) _insights.Children.Add(Ui.Faint("Não identificado pela base de conhecimento: " + Fmt.Bytes(unk.Alloc) + " (veja Pastas responsáveis).", 11.5).M(20, 4, 0, 0));
                if (s.Reconciliation.Unidentified > 0) _insights.Children.Add(Ui.Faint("Diferença para o ocupado informado pelo Windows: " + Fmt.Bytes(s.Reconciliation.Unidentified) + " (veja Conciliação).", 11.5).M(20, 2, 0, 0));
            }

            _alerts.Children.Clear();
            var recent = Host.Services.Alerts?.Recent ?? new List<Core.Alerts.Alert>();
            if (recent.Count == 0) _alerts.Children.Add(Ui.Muted("Nenhum alerta nesta sessão."));
            foreach (var a in recent.Take(6))
                _alerts.Children.Add(Ui.V(Ui.Row((Ui.T(a.Title, 13, a.Warning ? Theme.Yellow : Theme.Text, FontWeights.SemiBold), Ui.Star()), (Ui.Faint(a.Time.ToString("HH:mm")), Ui.Auto)), Ui.Faint(a.Text, 11.5, true)).M(0, 0, 0, 8));

            _status.Children.Clear();
            bool gate = SafetyGate.IsOpen;
            _status.Children.Add(Line(gate ? Icons.Check : Icons.Lock, gate ? Theme.Green : Theme.Yellow, gate ? "Autoteste de segurança aprovado nesta versão: limpeza liberada (sempre com simulação e autorização)." : "Limpeza bloqueada até o autoteste de segurança ser aprovado (Limpeza segura > Executar autoteste)."));
            var em = Host.Services.History?.EmergencyMode == true;
            if (em) _status.Children.Add(Line(Icons.Warning, Theme.Red, "Modo de emergência: espaço crítico. Registros reduzidos e nenhuma transferência é iniciada."));
            var drive = Host.Services.Drive;
            _status.Children.Add(Line(Icons.Cloud, Theme.Text2, drive == null ? "Verificando o Google Drive…" : !drive.Installed ? "Google Drive para computador não encontrado." : drive.Running ? "Google Drive para computador em execução" + (drive.MountRoot != null ? " (" + drive.MountRoot.TrimEnd('\\') + ")" : "") + "." : "Google Drive instalado, mas parado."));
            _status.Children.Add(Line(Icons.Spark, Theme.Text2, Host.Services.Assistant.HasKey ? "Assistente de IA configurado (opcional)." : "Assistente de IA sem chave (opcional; o restante funciona sem ele)."));
            _status.Children.Add(Line(Icons.History, Theme.Text2, Host.Settings.TrackFileChanges ? "Rastreador de crescimento ativo." : "Rastreador de crescimento desligado."));
        }

        static FrameworkElement Line(string icon, Brush c, string text) => Ui.Row((Icons.Make(icon, c, 16).M(0, 1, 10, 0), Ui.Auto), (Ui.T(text, 12.5, Theme.Text2, null, true), Ui.Star())).M(0, 0, 0, 8);
    }
}
