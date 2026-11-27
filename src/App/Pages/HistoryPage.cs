using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SinaisDoPC.Core;
using SinaisDoPC.Core.History;

namespace SinaisDoPC.App
{
    /// <summary>Histórico de consumo de disco e "Para onde foi meu espaço?".</summary>
    public sealed class HistoryPage : PageBase
    {
        public HistoryPage(AppHost h) : base(h) { }
        public override string Key => "history";
        public override string Title => "Histórico de consumo";
        public override string Icon => Icons.History;

        TimeSpan _span = TimeSpan.FromHours(24);
        readonly ContentControl _content = new ContentControl();

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Histórico de consumo", "Quando, onde e quanto espaço passou a ser ocupado. Registros compactos e limitados (" + Host.Settings.HistoryMaxMb + " MB, " + Host.Settings.HistoryRetentionDays + " dias)."));
            var spans = Ui.H(
                Ui.Pill("24 horas", "span", true, () => { _span = TimeSpan.FromHours(24); Refresh(); }),
                Ui.Pill("7 dias", "span", false, () => { _span = TimeSpan.FromDays(7); Refresh(); }),
                Ui.Pill("30 dias", "span", false, () => { _span = TimeSpan.FromDays(30); Refresh(); }),
                Ui.Pill("90 dias", "span", false, () => { _span = TimeSpan.FromDays(90); Refresh(); }));
            root.Children.Add(spans);
            root.Children.Add(_content);
            return Ui.Scroll(root);
        }

        public override void OnShow() => Refresh();

        void Refresh()
        {
            var hist = Host.Services.History;
            var s = new StackPanel();
            // Espaço livre ao longo do tempo
            var samples = hist.FreeSamples(_span);
            foreach (var vol in samples.SelectMany(x => x.Free.Keys).Distinct())
            {
                var pts = samples.Where(x => x.Free.ContainsKey(vol)).ToList();
                var chart = new LineChart { Height = 160, AutoMax = true, Capacity = Math.Max(2, pts.Count), LineColor = Theme.AccentC, Format = v => Fmt.Bytes(v) + " livres" };
                chart.SetValues(pts.Select(x => (double)x.Free[vol]).ToArray());
                chart.XLabels = pts.Select(x => Fmt.Date(x.Time)).ToArray();
                long delta = pts.Count >= 2 ? pts.Last().Free[vol] - pts.First().Free[vol] : 0;
                s.Children.Add(Ui.Card(Ui.V(
                    Ui.Row((Ui.H2("Espaço livre em " + vol), Ui.Star()), (Ui.Big((delta > 0 ? "+" : "") + Fmt.Bytes(delta), 22, delta < 0 ? Theme.Orange : Theme.Green), Ui.Auto)),
                    Ui.Faint(pts.Count >= 2 ? "De " + Fmt.Date(pts.First().Time) + " a " + Fmt.Date(pts.Last().Time) + " · " + pts.Count + " amostras" : "Ainda há poucas amostras. O registro é feito a cada 10 minutos enquanto o aplicativo está aberto.", 11.5).M(0, 2, 0, 8),
                    chart)));
            }
            if (samples.Count == 0) s.Children.Add(Ui.Card(Ui.Muted("Ainda não há amostras de espaço livre. O primeiro registro acontece alguns segundos após a abertura do aplicativo e depois a cada 10 minutos.")));

            // Crescimento por pasta
            bool partial; int n;
            var growth = hist.Growth(_span, out partial, out n);
            var grow = new StackPanel();
            var top = growth.Where(g => g.Delta > 0).Take(15).ToList();
            var bars = new BarChart { Height = 120 };
            bars.Set(top.Select(g => (double)g.Delta).ToArray(), top.Select(g => g.Path).ToArray());
            grow.Children.Add(bars.M(0, 6, 0, 10));
            foreach (var g in top)
                grow.Children.Add(Ui.V(Ui.Row((Ui.T(g.Path, 12.5, Theme.Text, null, true), Ui.Star()), (Ui.T("+" + Fmt.Bytes(g.Delta), 13, Theme.Orange, FontWeights.SemiBold), Ui.Px(110))),
                    Ui.Faint(g.Created + " arquivos novos · " + g.Changed + " alterados · " + g.Deleted + " removidos", 11)).M(0, 4, 0, 4));
            foreach (var g in growth.Where(x => x.Delta < 0).OrderBy(x => x.Delta).Take(6))
                grow.Children.Add(Ui.Row((Ui.T(g.Path, 12.5, Theme.Text2, null, true), Ui.Star()), (Ui.T(Fmt.Bytes(g.Delta), 13, Theme.Green, FontWeights.SemiBold), Ui.Px(110))).M(0, 4, 0, 4));
            if (growth.Count == 0) grow.Children.Add(Ui.Muted(Host.Settings.TrackFileChanges ? "Nenhuma alteração registrada neste período ainda." : "O rastreador de alterações está desligado em Configurações e segurança."));
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Crescimento por pasta"),
                Ui.Faint("Medido a partir das alterações que o Windows informou ao aplicativo (" + n + " intervalos de 10 minutos). " + (partial ? "Em alguns intervalos o volume de alterações excedeu o limite e parte dos eventos foi perdida: os números são um mínimo. " : "") + "Arquivos já existentes entram na conta a partir da primeira alteração observada.", 11.5, true).M(0, 2, 0, 0), grow)));

            var files = hist.BigFileChanges(_span).Where(x => x.Value > 0).Take(15).ToList();
            if (files.Count > 0)
            {
                var fl = new StackPanel();
                foreach (var f in files) fl.Children.Add(Ui.Row((Ui.T(f.Key, 12.5, Theme.Text, null, true), Ui.Star()), (Ui.T("+" + Fmt.Bytes(f.Value), 13, Theme.Orange, FontWeights.SemiBold), Ui.Px(110))).M(0, 3, 0, 3));
                s.Children.Add(Ui.Card(Ui.V(Ui.H2("Arquivos recém-criados ou ampliados (50 MB ou mais)"), fl.M(0, 8, 0, 0))));
            }

            // Atividade de gravação
            var writes = hist.Writes(_span).OrderByDescending(x => x.Value).Take(12).ToList();
            var wl = new StackPanel();
            long wmax = Math.Max(1, writes.Select(x => x.Value).DefaultIfEmpty(1).Max());
            foreach (var w in writes) wl.Children.Add(Ui.V(Ui.Row((Ui.T(w.Key, 12.5), Ui.Star()), (Ui.T(Fmt.Bytes(w.Value), 12.5, Theme.Text2), Ui.Px(110))), Ui.Meter(100.0 * w.Value / wmax, Theme.BlueC, 4).M(0, 4, 0, 6)));
            if (writes.Count == 0) wl.Children.Add(Ui.Muted("Ainda sem registros de gravação."));
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Atividade de gravação por programa"),
                Ui.Faint("Bytes gravados segundo os contadores de E/S do Windows (inclui gravações que depois foram apagadas ou sobrescritas e gravações em rede). Gravar não significa ocupar espaço: compare com o crescimento por pasta antes de concluir algo.", 11.5, true).M(0, 2, 0, 8), wl)));

            s.Children.Add(WhereDidItGo());
            _content.Content = s;
        }

        FrameworkElement WhereDidItGo()
        {
            var hist = Host.Services.History;
            var snaps = hist.Snapshots();
            var s = Ui.V(Ui.H2("Para onde foi meu espaço?"), Ui.Faint("Compara duas análises completas da mesma unidade. Cada análise concluída é guardada automaticamente (pastas a partir de 64 MB e os 400 maiores arquivos).", 11.5, true).M(0, 2, 0, 10));
            var byVol = snaps.GroupBy(x => x.Volume).ToList();
            if (byVol.All(g => g.Count() < 2))
            {
                s.Children.Add(Ui.Muted(snaps.Count == 0 ? "Nenhuma análise guardada ainda. Rode a Análise de armazenamento agora e de novo daqui a alguns dias; o aplicativo também faz uma análise automática em segundo plano a cada " + Host.Settings.SnapshotIntervalHours + " h, com o computador ocioso." : "Só há uma análise guardada. A comparação fica disponível a partir da segunda."));
                return Ui.Card(s);
            }
            var result = new ContentControl();
            foreach (var g in byVol.Where(x => x.Count() >= 2))
            {
                var list = g.ToList();
                SnapshotInfo a = list[1], b = list[0];
                var pickA = new WrapPanel(); var pickB = new WrapPanel();
                foreach (var x in list.Take(12))
                {
                    var item = x;
                    pickA.Children.Add(Ui.Pill(Fmt.Date(x.Time), "snapA" + g.Key, x == a, () => { a = item; }));
                    pickB.Children.Add(Ui.Pill(Fmt.Date(x.Time), "snapB" + g.Key, x == b, () => { b = item; }));
                }
                s.Children.Add(Ui.T("Unidade " + g.Key, 13.5, Theme.Text, FontWeights.SemiBold).M(0, 6, 0, 4));
                s.Children.Add(Ui.Faint("Antes:")); s.Children.Add(pickA);
                s.Children.Add(Ui.Faint("Depois:")); s.Children.Add(pickB);
                s.Children.Add(Ui.Primary("Comparar", () => Compare(a, b, result), Icons.Search).M(0, 6, 0, 0));
            }
            s.Children.Add(result.M(0, 12, 0, 0));
            return Ui.Card(s);
        }

        void Compare(SnapshotInfo a, SnapshotInfo b, ContentControl target)
        {
            if (a.Time > b.Time) { var t = a; a = b; b = t; }
            target.Content = Ui.Muted("Comparando…");
            Task.Run(() => HistoryService.Compare(HistoryService.Load(a.File), HistoryService.Load(b.File))).ContinueWith(t => Post(() =>
            {
                if (t.IsFaulted) { target.Content = Ui.Muted("Não foi possível comparar: " + t.Exception.GetBaseException().Message); return; }
                var d = t.Result;
                var s = new StackPanel();
                s.Children.Add(Ui.T("Ocupação de " + Fmt.Date(d.A.Time) + " para " + Fmt.Date(d.B.Time) + ": " + (d.UsedDelta >= 0 ? "+" : "") + Fmt.Bytes(d.UsedDelta), 15, d.UsedDelta > 0 ? Theme.Orange : Theme.Green, FontWeights.SemiBold, true));
                long explained = d.Folders.Where(f => f.Value > 0).Sum(f => f.Value);
                s.Children.Add(Ui.Faint("As pastas abaixo explicam " + Fmt.Bytes(explained) + " de aumento. O restante vem de pastas abaixo do limite guardado (64 MB) ou de áreas que a análise não lê; o aplicativo não atribui essa diferença a nada.", 11.5, true).M(0, 4, 0, 8));
                foreach (var f in d.Folders.Where(x => x.Value > 0).Take(20)) s.Children.Add(Ui.Row((Ui.T(f.Key, 12.5, Theme.Text, null, true), Ui.Star()), (Ui.T("+" + Fmt.Bytes(f.Value), 13, Theme.Orange, FontWeights.SemiBold), Ui.Px(110))).M(0, 3, 0, 3));
                foreach (var f in d.Folders.Where(x => x.Value < 0).OrderBy(x => x.Value).Take(8)) s.Children.Add(Ui.Row((Ui.T(f.Key, 12.5, Theme.Text2, null, true), Ui.Star()), (Ui.T(Fmt.Bytes(f.Value), 13, Theme.Green, FontWeights.SemiBold), Ui.Px(110))).M(0, 3, 0, 3));
                s.Children.Add(Ui.T("Por categoria", 13, Theme.Text2, FontWeights.SemiBold).M(0, 12, 0, 4));
                foreach (var c in d.Categories.Take(10))
                {
                    Core.Storage.Category cat; Enum.TryParse(c.Key, out cat);
                    s.Children.Add(Ui.Row((Ui.T(Core.Storage.Names.Of(cat), 12.5), Ui.Star()), (Ui.T((c.Value > 0 ? "+" : "") + Fmt.Bytes(c.Value), 12.5, c.Value > 0 ? Theme.Orange : Theme.Green), Ui.Px(110))).M(0, 2, 0, 2));
                }
                if (d.NewOrGrownFiles.Count > 0)
                {
                    s.Children.Add(Ui.T("Arquivos grandes novos ou maiores", 13, Theme.Text2, FontWeights.SemiBold).M(0, 12, 0, 4));
                    foreach (var f in d.NewOrGrownFiles.Take(12)) s.Children.Add(Ui.Row((Ui.T(f.Key, 12, Theme.Text, null, true), Ui.Star()), (Ui.T("+" + Fmt.Bytes(f.Value), 12.5, Theme.Orange), Ui.Px(110))).M(0, 2, 0, 2));
                }
                s.Children.Add(Ui.Btn("Pedir explicação ao assistente", () => Host.Main?.AskAssistant("Para onde foi meu espaço? Compare minhas análises de " + Fmt.Date(d.A.Time) + " e " + Fmt.Date(d.B.Time) + ". Aumento total: " + Fmt.Bytes(d.UsedDelta) + ". Maiores aumentos: " + string.Join("; ", d.Folders.Where(x => x.Value > 0).Take(8).Select(x => (Host.Settings.AiAllowFullPaths ? x.Key : PathUtil.Anonymize(x.Key)) + " +" + Fmt.Bytes(x.Value)))), Icons.Spark).M(0, 12, 0, 0));
                target.Content = s;
            }));
        }
    }
}
