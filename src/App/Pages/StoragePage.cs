using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinaisDoPC.Core;
using SinaisDoPC.Core.AiTools;
using SinaisDoPC.Core.Duplicates;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Native;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    /// <summary>Investigador de armazenamento: mapa, categorias, programas, pastas, extensões, arquivos, conciliação, IA e duplicados.</summary>
    public sealed class StoragePage : PageBase
    {
        public StoragePage(AppHost h) : base(h) { }
        public override string Key => "storage";
        public override string Title => "Análise de armazenamento";
        public override string Icon => Icons.Storage;

        string _root;
        ScanSession _session;
        DirNode _node;
        CancellationTokenSource _cts;
        bool _byRisk;
        string _tab = "mapa";
        readonly StackPanel _volumes = new StackPanel { Orientation = Orientation.Horizontal };
        readonly TextBlock _progress = Ui.Muted("", 12.5);
        readonly Grid _progressMeter = Ui.Meter(0, Theme.AccentC, 5);
        Button _scanBtn, _cancelBtn;
        CheckBox _fastMode;
        readonly ContentControl _body = new ContentControl();
        readonly ContentControl _details = new ContentControl();
        readonly WrapPanel _tabs = new WrapPanel();

        protected override FrameworkElement Build()
        {
            var root = new DockPanel { Margin = new Thickness(28, 24, 28, 18) };
            _scanBtn = Ui.Primary("Analisar", StartScan, Icons.Search);
            _cancelBtn = Ui.Btn("Cancelar", () => _cts?.Cancel(), Icons.Stop);
            _cancelBtn.IsEnabled = false;
            _fastMode = new CheckBox { Content = "Modo rápido (usa mais disco e processador)", IsChecked = !Host.Settings.ScanBackgroundMode, VerticalAlignment = VerticalAlignment.Center };
            var header = Header("Análise de armazenamento", "Somente leitura: nada é alterado, e arquivos em nuvem não são baixados.", _fastMode, _cancelBtn, _scanBtn);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var top = Ui.V(_volumes, _progress.M(0, 8, 0, 4), _progressMeter);
            _progressMeter.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top.M(0, 0, 0, 10));

            foreach (var t in new[] { ("mapa", "Mapa"), ("categorias", "Categorias"), ("programas", "Programas"), ("pastas", "Pastas responsáveis"), ("extensoes", "Extensões"), ("arquivos", "Maiores arquivos"), ("recentes", "Recentes"), ("conciliacao", "Conciliação"), ("ia", "IA e desenvolvimento"), ("duplicados", "Duplicados") })
            {
                var key = t.Item1;
                _tabs.Children.Add(Ui.Pill(t.Item2, "storagetab", key == _tab, () => { _tab = key; Render(); }));
            }
            DockPanel.SetDock(_tabs, Dock.Top);
            root.Children.Add(_tabs.M(0, 0, 0, 6));

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star(2.2) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Px(14) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Grid.SetColumn(_body, 0); Grid.SetColumn(_details, 2);
            g.Children.Add(_body); g.Children.Add(_details);
            root.Children.Add(g);
            return root;
        }

        /// <summary>Se verdadeiro, a próxima exibição inicia a análise da unidade selecionada.</summary>
        public bool AutoScan;

        public override void OnShow()
        {
            _volumes.Children.Clear();
            var vols = VolumeInfo.LocalVolumes().Where(v => !v.IsCloudVirtual).ToList();
            if (_root == null) _root = vols.FirstOrDefault()?.Root;
            foreach (var v in vols)
            {
                var root = v.Root;
                var label = v.Letter + (string.IsNullOrEmpty(v.Label) ? "" : " " + v.Label) + " · " + Fmt.Bytes(v.Free) + " livres de " + Fmt.Bytes(v.Total);
                _volumes.Children.Add(Ui.Pill(label, "vol", root == _root, () => { _root = root; Load(); }));
            }
            _volumes.Children.Add(Ui.Pill("Outra pasta…", "vol", false, () =>
            {
                var p = Dialogs.PickFolder("Escolha a pasta que será analisada (somente leitura).");
                if (p != null) { _root = p; Load(); StartScan(); }
            }));
            if (Host.Services.Drive?.MountRoot != null)
                _volumes.Children.Add(Ui.Faint("A unidade " + Host.Services.Drive.MountRoot.TrimEnd('\\') + " do Google Drive não é varrida (veja Meu Espaço na Nuvem).", 11.5).VCenter().M(8, 0, 0, 6));
            Load();
            if (AutoScan && _session == null) { AutoScan = false; StartScan(); }
        }

        void Load()
        {
            _session = _root == null ? null : Host.Storage.Get(_root);
            _node = _session?.Result.Root;
            if (_session == null) _progress.Text = "Nenhuma análise de " + _root + " nesta sessão. Clique em Analisar. Uma unidade inteira leva de 1 a 5 minutos.";
            else _progress.Text = "Análise de " + Fmt.Date(_session.Result.Finished) + ": " + Fmt.Num(_session.Result.TotalDirs) + " pastas e " + Fmt.Num(_session.Result.TotalFiles) + " arquivos em " + Fmt.Duration(_session.Result.Duration) + ".";
            Render();
        }

        void StartScan()
        {
            if (_root == null || _cts != null) return;
            _cts = new CancellationTokenSource();
            _scanBtn.IsEnabled = false; _cancelBtn.IsEnabled = true;
            _progressMeter.Visibility = Visibility.Visible;
            long expected = 0;
            var vol = VolumeInfo.LocalVolumes().FirstOrDefault(v => _root.StartsWith(v.Root, StringComparison.OrdinalIgnoreCase));
            if (vol != null && _root.Length <= 3) expected = (long)(vol.Total - vol.Free);
            var prog = new Progress<ScanProgress>(p =>
            {
                _progress.Text = "Analisando… " + Fmt.Num(p.Dirs) + " pastas, " + Fmt.Num(p.Files) + " arquivos, " + Fmt.Bytes(p.Bytes) + " · " + Fmt.Duration(p.Elapsed) + (p.Current != null ? "\n" + p.Current : "");
                if (expected > 0) Ui.SetMeter(_progressMeter, 100.0 * p.Bytes / expected, null);
            });
            var bg = _fastMode.IsChecked != true;
            Host.Storage.ScanAsync(_root, prog, _cts.Token, bg).ContinueWith(t => Post(() =>
            {
                _cts = null; _scanBtn.IsEnabled = true; _cancelBtn.IsEnabled = false; _progressMeter.Visibility = Visibility.Collapsed;
                if (t.IsFaulted) { _progress.Text = "A análise falhou: " + t.Exception.GetBaseException().Message; return; }
                if (t.IsCanceled || t.Result.Result.Cancelled) { _progress.Text = "Análise cancelada. Resultados parciais não são exibidos para não induzir a conclusões erradas."; return; }
                Load();
            }));
        }

        void Render()
        {
            _details.Content = null;
            if (_tab == "ia") { _body.Content = AiView(); return; }
            if (_tab == "duplicados") { _body.Content = DupView(); return; }
            if (_session == null) { _body.Content = Ui.Card(Ui.Muted("Rode uma análise para ver este painel.")); return; }
            switch (_tab)
            {
                case "categorias": _body.Content = CategoriesView(); break;
                case "programas": _body.Content = ProgramsView(); break;
                case "pastas": _body.Content = HotspotsView(); break;
                case "extensoes": _body.Content = ExtensionsView(); break;
                case "arquivos": _body.Content = FilesView(_session.Result.BigFiles.Take(200), "Os 200 maiores arquivos (a partir de 4 MB)."); break;
                case "recentes": _body.Content = RecentView(); break;
                case "conciliacao": _body.Content = ReconView(); break;
                default: _body.Content = MapView(); break;
            }
        }

        // ---------------- Mapa (treemap) ----------------

        FrameworkElement MapView()
        {
            var crumbs = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            var chain = new List<DirNode>();
            for (var n = _node; n != null; n = n.Parent) chain.Insert(0, n);
            foreach (var n in chain)
            {
                var target = n;
                var b = Ui.Ghost(n.Parent == null ? n.Name.TrimEnd('\\') : n.Name, () => { _node = target; Render(); });
                b.Padding = new Thickness(6, 3, 6, 3);
                crumbs.Children.Add(b);
                if (n != _node) crumbs.Children.Add(Icons.Make(Icons.ChevronRight, Theme.Text3, 12).VCenter());
            }
            var colorBy = Ui.H(Ui.Faint("Cor por:").VCenter().M(0, 0, 8, 6),
                Ui.Pill("categoria", "colorby", !_byRisk, () => { _byRisk = false; Render(); }),
                Ui.Pill("risco", "colorby", _byRisk, () => { _byRisk = true; Render(); }));
            var tm = new Treemap { MinHeight = 420 };
            var items = new List<TreemapItem>();
            foreach (var c in _node.Children)
                items.Add(new TreemapItem { Label = c.Name, Value = c.Alloc, Color = ColorOf(c.Class), Tag = c, Drillable = c.Children.Length > 0 || c.Files.Length > 0, Tooltip = Tip(c) });
            foreach (var f in _node.Files)
                items.Add(new TreemapItem { Label = f.Name, Value = f.Alloc, Color = ColorOf(f.Class), Tag = f, Tooltip = f.Name + "\n" + Fmt.Bytes(f.Alloc) + " no disco · " + (f.Class?.Rule?.Label ?? "não identificado") });
            if (_node.SmallDirsAlloc > 0) items.Add(new TreemapItem { Label = Fmt.Num(_node.SmallDirs) + " pastas pequenas", Value = _node.SmallDirsAlloc, Color = Theme.C("#3B4558"), Tooltip = "Subpastas menores que 1 MB, agrupadas para poupar memória." });
            var loose = _node.LooseFilesAlloc;
            if (loose > 0) items.Add(new TreemapItem { Label = Fmt.Num(_node.LooseFilesCount) + " arquivos menores", Value = loose, Color = Theme.C("#4A5468"), Tooltip = "Arquivos menores que 4 MB diretamente nesta pasta." });
            tm.SetItems(items);
            tm.ItemSelected += it => { if (it.Tag is DirNode d) ShowDir(d); else if (it.Tag is FileItem f) ShowFile(f); };
            tm.ItemClicked += it => { if (it.Tag is DirNode d && (d.Children.Length > 0 || d.Files.Length > 0)) { _node = d; Render(); } };
            ShowDir(_node);
            var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (_byRisk) foreach (Risk r in Enum.GetValues(typeof(Risk))) legend.Children.Add(Ui.H(Ui.Dot(Theme.RiskColor(r)), Ui.Faint(Names.Short(r)).M(6, 0, 14, 0)));
            else foreach (var c in _node.Children.Select(x => x.Class?.Category ?? Category.Desconhecido).Concat(_node.Files.Select(f => f.Class?.Category ?? Category.Desconhecido)).Distinct())
                    legend.Children.Add(Ui.H(Ui.Dot(Theme.CategoryColor(c)), Ui.Faint(Names.Of(c)).M(6, 0, 14, 0)));
            var dp = new DockPanel();
            var head = Ui.V(crumbs, colorBy, Ui.Faint("Clique para ver detalhes; clique numa pasta para entrar nela.").M(0, 0, 0, 6));
            DockPanel.SetDock(head, Dock.Top); dp.Children.Add(head);
            DockPanel.SetDock(legend, Dock.Bottom); dp.Children.Add(legend);
            dp.Children.Add(tm);
            return dp;
        }

        Color ColorOf(Classification c) => _byRisk ? Theme.RiskColor(c?.Risk ?? Risk.Cinza) : Theme.CategoryColor(c?.Category ?? Category.Desconhecido);

        static string Tip(DirNode d) => d.Name + "\n" + Fmt.Bytes(d.Alloc) + " no disco · " + Fmt.Num(d.FileCount) + " arquivos\n" + (d.Class?.Rule?.Label ?? "Não identificado") + " · " + Names.Short(d.Class?.Risk ?? Risk.Cinza);

        // ---------------- Detalhes ----------------

        void ShowDir(DirNode d)
        {
            var cls = d.Class ?? Classification.Unknown;
            var s = Ui.V(
                Ui.T(d.Parent == null ? d.Name : d.Name, 16, Theme.Text, FontWeights.SemiBold, true),
                Ui.Faint(d.FullPath, 11.5, true).M(0, 2, 0, 10),
                RiskBadge(cls),
                Ui.KeyValue("Espaço no disco", Fmt.Bytes(d.Alloc)),
                Ui.KeyValue("Tamanho lógico", Fmt.Bytes(d.Logical)),
                Ui.KeyValue("Arquivos / pastas", Fmt.Num(d.FileCount) + " / " + Fmt.Num(d.DirCount)),
                d.CloudFiles > 0 ? Ui.KeyValue("Arquivos de nuvem", Fmt.Num(d.CloudFiles) + " (" + Fmt.Bytes(d.CloudLogical) + " lógicos)") : null,
                Ui.KeyValue("Criada em", Fmt.Date(d.CreatedDate)),
                Ui.KeyValue("Modificação mais recente", Fmt.Date(d.ModifiedDate)),
                d.IsInaccessible ? Ui.T("Sem permissão de leitura (código " + d.Error + "). O conteúdo desta pasta é desconhecido.", 12.5, Theme.Yellow, null, true).M(0, 6, 0, 0) : null);
            AddRuleInfo(s, cls, d.Alloc);
            s.Children.Add(Ui.H(Ui.Btn("Abrir no Explorador", () => Ui.RevealInExplorer(d.FullPath), Icons.External), Ui.Ghost("Proteger", () => Protect(d.FullPath), Icons.Lock).Tip("Adicionar à lista permanente de proteção")).M(0, 12, 0, 0));
            s.Children.Add(Ui.Ghost("Perguntar ao assistente", () => Host.Main?.AskAssistant("O que é a pasta " + (Host.Settings.AiAllowFullPaths ? d.FullPath : PathUtil.Anonymize(d.FullPath)) + " (" + Fmt.Bytes(d.Alloc) + ") e é seguro mexer nela?"), Icons.Spark).M(0, 6, 0, 0));
            _details.Content = Ui.Scroll(Ui.Card(s));
        }

        void ShowFile(FileItem f)
        {
            var cls = f.Class ?? Classification.Unknown;
            var s = Ui.V(
                Ui.T(f.Name, 16, Theme.Text, FontWeights.SemiBold, true),
                Ui.Faint(f.FullPath, 11.5, true).M(0, 2, 0, 10),
                RiskBadge(cls),
                Ui.KeyValue("Espaço no disco", Fmt.Bytes(f.Alloc)),
                Ui.KeyValue("Tamanho lógico", Fmt.Bytes(f.Logical)),
                Ui.KeyValue("Criado em", Fmt.Date(f.CreatedDate)),
                Ui.KeyValue("Modificado em", Fmt.Date(f.ModifiedDate)),
                f.IsCloudFile ? Ui.KeyValue("Nuvem", "Arquivo de um serviço de nuvem; " + Fmt.Bytes(f.Alloc) + " estão neste disco") : null);
            AddRuleInfo(s, cls, f.Alloc);
            s.Children.Add(Ui.H(Ui.Btn("Mostrar no Explorador", () => Ui.RevealInExplorer(f.FullPath), Icons.External), Ui.Ghost("Proteger", () => Protect(f.FullPath), Icons.Lock)).M(0, 12, 0, 0));
            _details.Content = Ui.Scroll(Ui.Card(s));
        }

        static FrameworkElement RiskBadge(Classification c) => Ui.V(Ui.Badge(Names.Of(c.Risk), Theme.RiskColor(c.Risk)), Ui.Faint(Names.Explain(c.Risk), 11.5, true).M(0, 4, 0, 10));

        void AddRuleInfo(StackPanel s, Classification c, long size)
        {
            s.Children.Add(Ui.Divider());
            if (c.Rule == null)
            {
                s.Children.Add(Ui.Muted("Finalidade não identificada pela base de conhecimento. A exclusão fica bloqueada. Se for seu, você pode protegê-lo ou transferi-lo; se não souber o que é, pergunte ao assistente.", 12));
                s.Children.Add(Ui.KeyValue("Espaço recuperável", "0 B (não elegível)"));
                return;
            }
            var r = c.Rule;
            s.Children.Add(Ui.KeyValue("Categoria", Names.Of(r.Category)));
            s.Children.Add(Ui.KeyValue("Identificado como", r.Label + (c.Inherited ? " (pasta interna)" : "")));
            if (r.App != null) s.Children.Add(Ui.KeyValue("Aplicativo responsável", r.App));
            s.Children.Add(Ui.KeyValue("Finalidade", r.Purpose));
            s.Children.Add(Ui.KeyValue("O que fazer", r.Action));
            s.Children.Add(Ui.KeyValue("Evidência", r.Evidence));
            string rec = r.CleanupRuleId != null ? "Até " + Fmt.Bytes(size) + ", só após a simulação da Limpeza segura (regra " + r.CleanupRuleId + ") excluir itens em uso, recentes ou protegidos."
                : r.Risk == Risk.Laranja && r.Transferable ? "Não entra em limpeza. Pode ser transferido para a nuvem (" + Fmt.Bytes(size) + ")."
                : "0 B pela Limpeza segura (não elegível).";
            s.Children.Add(Ui.KeyValue("Espaço recuperável", rec));
            if (r.CleanupRuleId != null)
                s.Children.Add(Ui.Btn("Simular na Limpeza segura", () => Host.Main?.Navigate("cleanup"), Icons.Shield).M(0, 8, 0, 0));
        }

        void Protect(string path)
        {
            if (!Host.Settings.ProtectedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) { Host.Settings.ProtectedPaths.Add(path); Host.Settings.Save(); }
            Dialogs.Info(Window.GetWindow(View), "Protegido", path + "\n\nAdicionado à lista permanente de proteção. Nenhuma limpeza ou migração vai tocar neste item. A classificação é atualizada na próxima análise.");
        }

        // ---------------- Listas ----------------

        static Border RowBorder(UIElement child) => new Border { Child = child, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };

        FrameworkElement CategoriesView()
        {
            var r = _session.Result;
            var cats = r.ByCategory().OrderByDescending(k => k.Value.Alloc).ToList();
            long total = Math.Max(1, cats.Sum(c => c.Value.Alloc));
            var bar = new StackBar { Height = 16 };
            bar.Set(cats.Select(c => new KeyValuePair<double, Color>(c.Value.Alloc, Theme.CategoryColor(c.Key))), total);
            var list = new StackPanel();
            foreach (var c in cats)
            {
                var cat = c.Key;
                var row = Ui.Row((Ui.H(Ui.Dot(Theme.CategoryColor(cat)), Ui.T(Names.Of(cat), 13.5).M(10, 0, 0, 0)), Ui.Star()),
                    (Ui.T(Fmt.Num(c.Value.Count) + " arq.", 12.5, Theme.Text3), Ui.Px(110)), (Ui.T(Fmt.Pct(100.0 * c.Value.Alloc / total, 1), 12.5, Theme.Text2), Ui.Px(70)), (Ui.T(Fmt.Bytes(c.Value.Alloc), 13.5, Theme.Text, FontWeights.SemiBold), Ui.Px(100)));
                var b = RowBorder(row);
                b.MouseLeftButtonUp += (s, e) => ShowCategory(cat);
                list.Children.Add(b);
            }
            var risk = r.ByRisk();
            var riskRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (Risk rk in Enum.GetValues(typeof(Risk)))
            {
                long v; risk.TryGetValue(rk, out v);
                riskRow.Children.Add(Ui.V(Ui.H(Ui.Dot(Theme.RiskColor(rk)), Ui.Faint(Names.Short(rk)).M(6, 0, 0, 0)), Ui.T(Fmt.Bytes(v), 15, Theme.Text, FontWeights.SemiBold)).M(0, 0, 26, 6));
            }
            return Ui.Scroll(Ui.V(
                Ui.Card(Ui.V(Ui.H2("Composição por categoria"), Ui.Faint("Cada arquivo é contado uma única vez, na categoria da regra mais específica.").M(0, 2, 0, 10), bar, list.M(0, 10, 0, 0))),
                Ui.Card(Ui.V(Ui.H2("Por nível de risco"), riskRow.M(0, 8, 0, 0), Ui.Faint("Só itens verdes podem entrar na Limpeza segura, e cada arquivo ainda é revalidado.", 11.5, true)))));
        }

        void ShowCategory(Category cat)
        {
            var rules = _session.Result.RuleStats.Where(x => (x.Rule?.Category ?? Category.Desconhecido) == cat).OrderByDescending(x => x.Alloc).Take(30);
            var s = Ui.V(Ui.H2(Names.Of(cat)));
            foreach (var r in rules)
            {
                s.Children.Add(Ui.Row((Ui.T(r.Rule?.Label ?? "Não identificado", 12.5, Theme.Text, null, true), Ui.Star()), (Ui.T(Fmt.Bytes(r.Alloc), 12.5, Theme.Text2), Ui.Auto)).M(0, 6, 0, 0));
                if (r.Rule != null) s.Children.Add(Ui.Faint(Names.Short(r.Rule.Risk) + " · " + r.Rule.Action, 11, true));
            }
            _details.Content = Ui.Scroll(Ui.Card(s));
        }

        FrameworkElement ProgramsView()
        {
            var r = _session.Result;
            var apps = r.RuleStats.Where(x => x.Rule?.App != null).GroupBy(x => x.Rule.App).Select(g => new { App = g.Key, Alloc = g.Sum(x => x.Alloc), Count = g.Sum(x => x.Count), Rules = g.OrderByDescending(x => x.Alloc).ToList() }).OrderByDescending(x => x.Alloc).ToList();
            var list = new StackPanel();
            long max = Math.Max(1, apps.Select(a => a.Alloc).DefaultIfEmpty(1).Max());
            foreach (var a in apps.Take(40))
            {
                var app = a;
                var row = Ui.V(Ui.Row((Ui.T(a.App, 13.5), Ui.Star()), (Ui.T(Fmt.Num(a.Count) + " arq.", 12, Theme.Text3), Ui.Px(110)), (Ui.T(Fmt.Bytes(a.Alloc), 13.5, Theme.Text, FontWeights.SemiBold), Ui.Px(100))), Ui.Meter(100.0 * a.Alloc / max, Theme.BlueC, 4).M(0, 5, 0, 0));
                var b = RowBorder(row);
                b.MouseLeftButtonUp += (s, e) =>
                {
                    var d = Ui.V(Ui.H2(app.App));
                    foreach (var x in app.Rules) d.Children.Add(Ui.V(Ui.Row((Ui.T(x.Rule.Label, 12.5, Theme.Text, null, true), Ui.Star()), (Ui.T(Fmt.Bytes(x.Alloc), 12.5, Theme.Text2), Ui.Auto)), Ui.Faint(Names.Short(x.Rule.Risk) + " · " + x.Rule.Action, 11, true)).M(0, 6, 0, 0));
                    _details.Content = Ui.Scroll(Ui.Card(d));
                };
                list.Children.Add(b);
            }
            return Ui.Scroll(Ui.Card(Ui.V(Ui.H2("Programas e serviços identificados"), Ui.Faint("Soma do que a base de conhecimento atribui a cada aplicativo. Pastas de dados sem regra conhecida ficam em \"não identificado\". Veja também a aba IA e desenvolvimento.", 11.5, true).M(0, 2, 0, 8), list)));
        }

        /// <summary>Pastas que concentram o espaço: grandes, e sem uma subpasta que responda pela maior parte delas.</summary>
        FrameworkElement HotspotsView()
        {
            var r = _session.Result;
            long min = Math.Max(256L << 20, r.Root.Alloc / 400);
            var spots = r.AllDirs().Where(d => d.Alloc >= min && d.Parent != null && !d.Children.Any(c => c.Alloc >= d.Alloc * 0.6)).OrderByDescending(d => d.Alloc).Take(80).ToList();
            var list = new StackPanel();
            foreach (var d in spots)
            {
                var node = d;
                var cls = d.Class ?? Classification.Unknown;
                var row = Ui.V(Ui.Row((Ui.H(Ui.Dot(Theme.RiskColor(cls.Risk)), Ui.T(d.FullPath, 12.5, Theme.Text).M(8, 0, 0, 0)), Ui.Star()), (Ui.T(Fmt.Bytes(d.Alloc), 13, Theme.Text, FontWeights.SemiBold), Ui.Px(100))),
                    Ui.Faint((cls.Rule?.Label ?? "Não identificado") + " · " + Fmt.Num(d.FileCount) + " arquivos · modificada em " + Fmt.DateShort(d.ModifiedDate), 11).M(17, 2, 0, 0));
                var b = RowBorder(row);
                b.MouseLeftButtonUp += (s, e) => ShowDir(node);
                b.MouseRightButtonUp += (s, e) => { _node = node; _tab = "mapa"; Render(); };
                list.Children.Add(b);
            }
            return Ui.Scroll(Ui.Card(Ui.V(Ui.H2("Pastas responsáveis pela ocupação"), Ui.Faint("Pastas a partir de " + Fmt.Bytes(min) + " cujo espaço não se concentra numa única subpasta. Clique para detalhes; clique com o botão direito para abrir no mapa.", 11.5, true).M(0, 2, 0, 8), list)));
        }

        FrameworkElement ExtensionsView()
        {
            var exts = _session.Result.Extensions.Values.OrderByDescending(e => e.Alloc).Take(60).ToList();
            long max = Math.Max(1, exts.Select(e => e.Alloc).DefaultIfEmpty(1).Max());
            var list = new StackPanel();
            foreach (var e in exts)
                list.Children.Add(RowBorder(Ui.V(Ui.Row((Ui.T(e.Ext, 13, Theme.Text), Ui.Star()), (Ui.T(Fmt.Num(e.Count) + " arq.", 12, Theme.Text3), Ui.Px(120)), (Ui.T(Fmt.Bytes(e.Logical) + " lógicos", 12, Theme.Text3), Ui.Px(140)), (Ui.T(Fmt.Bytes(e.Alloc), 13, Theme.Text, FontWeights.SemiBold), Ui.Px(100))),
                    Ui.Meter(100.0 * e.Alloc / max, Theme.VioletC, 4).M(0, 5, 0, 0))));
            return Ui.Scroll(Ui.Card(Ui.V(Ui.H2("Por extensão"), list.M(0, 8, 0, 0))));
        }

        FrameworkElement FilesView(IEnumerable<FileItem> files, string subtitle)
        {
            var list = new StackPanel();
            foreach (var f in files)
            {
                var file = f;
                var cls = f.Class ?? Classification.Unknown;
                var row = Ui.V(Ui.Row((Ui.H(Ui.Dot(Theme.RiskColor(cls.Risk)), Ui.T(f.Name, 13, Theme.Text).M(8, 0, 0, 0)), Ui.Star()), (Ui.T(Fmt.DateShort(f.ModifiedDate), 12, Theme.Text3), Ui.Px(100)), (Ui.T(Fmt.Bytes(f.Alloc), 13, Theme.Text, FontWeights.SemiBold), Ui.Px(100))),
                    Ui.Faint(f.Dir.FullPath + " · " + (cls.Rule?.Label ?? "não identificado"), 11).M(17, 2, 0, 0));
                var b = RowBorder(row);
                b.MouseLeftButtonUp += (s, e) => ShowFile(file);
                list.Children.Add(b);
            }
            if (list.Children.Count == 0) list.Children.Add(Ui.Muted("Nenhum arquivo nesta lista."));
            return Ui.Scroll(Ui.Card(Ui.V(Ui.H2("Arquivos"), Ui.Faint(subtitle, 11.5, true).M(0, 2, 0, 8), list)));
        }

        FrameworkElement RecentView()
        {
            var since = DateTime.Now.AddDays(-30);
            var files = _session.Result.BigFiles.Where(f => f.Alloc >= (10L << 20) && (f.ModifiedDate >= since || f.CreatedDate >= since)).OrderByDescending(f => Math.Max(f.Modified, f.Created)).Take(150);
            return FilesView(files, "Arquivos de 10 MB ou mais criados ou modificados nos últimos 30 dias (pela data do sistema de arquivos). O histórico de consumo mostra o crescimento medido ao longo do tempo.");
        }

        FrameworkElement ReconView()
        {
            var rec = _session.Reconciliation; var r = _session.Result;
            var s = Ui.V(Ui.H2("Conciliação com o sistema de arquivos"));
            if (!r.IsVolumeRoot) { s.Children.Add(Ui.Muted("A conciliação só existe para a análise de uma unidade inteira.")); return Ui.Scroll(Ui.Card(s)); }
            var g = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
            g.Children.Add(Ui.V(Ui.Faint("Ocupado segundo o Windows"), Ui.Big(Fmt.Bytes(rec.VolumeUsed), 22)).M(0, 0, 30, 8));
            g.Children.Add(Ui.V(Ui.Faint("Identificado pela análise"), Ui.Big(Fmt.Bytes(rec.Identified), 22, Theme.Accent)).M(0, 0, 30, 8));
            if (rec.Mft.HasValue) g.Children.Add(Ui.V(Ui.Faint("Tabela de arquivos (MFT)"), Ui.Big(Fmt.Bytes(rec.Mft.Value), 22)).M(0, 0, 30, 8));
            g.Children.Add(Ui.V(Ui.Faint("Não identificado"), Ui.Big(Fmt.Bytes(rec.Unidentified), 22, Theme.Yellow)).M(0, 0, 30, 8));
            s.Children.Add(g);
            var bar = new StackBar { Height = 14 };
            bar.Set(new[] { new KeyValuePair<double, Color>(rec.Identified, Theme.AccentC), new KeyValuePair<double, Color>(Math.Max(0, rec.Unidentified), Theme.YellowC) }, rec.VolumeUsed);
            s.Children.Add(bar.M(0, 0, 0, 14));
            s.Children.Add(Ui.T("O que pode compor o não identificado", 13.5, Theme.Text, FontWeights.SemiBold));
            s.Children.Add(Ui.Faint("Possibilidades que o Windows não deixa medir sem privilégios de administrador. Não são uma explicação comprovada.", 11.5, true).M(0, 2, 0, 4));
            foreach (var p in rec.PossibleComponents) s.Children.Add(Ui.Muted("• " + p, 12.5).M(0, 2, 0, 0));
            if (r.MftError != null) s.Children.Add(Ui.Faint(r.MftError, 11.5, true).M(0, 6, 0, 0));
            s.Children.Add(Ui.Divider());
            foreach (var n in rec.Notes) s.Children.Add(Ui.Muted("• " + n, 12.5).M(0, 2, 0, 0));
            s.Children.Add(Ui.KeyValue("Lixeira (sua conta)", r.RecycleBinBytes >= 0 ? Fmt.Bytes(r.RecycleBinBytes) : "não informado"));
            s.Children.Add(Ui.KeyValue("Método anti-duplicação", r.DedupMethod));
            s.Children.Add(Ui.KeyValue("Arquivos grandes conferidos no próprio arquivo", Fmt.Num(r.RefinedFiles)));
            s.Children.Add(Ui.Btn("Reabrir como administrador para ler pastas restritas", RelaunchAdmin, Icons.Lock).M(0, 10, 0, 0).Tip("Pede elevação ao Windows. Só use se quiser medir pastas como System Volume Information."));

            var inacc = Ui.V(Ui.H2("Pastas sem permissão de leitura (" + r.Inaccessible.Count + ")"));
            foreach (var d in r.Inaccessible.Take(60)) inacc.Children.Add(Ui.Faint(d.FullPath + "  (código " + d.Error + ")", 11.5, true).M(0, 3, 0, 0));
            var links = Ui.V(Ui.H2("Links não seguidos (" + Fmt.Num(r.Links.Count) + ")"));
            foreach (var grp in r.Links.GroupBy(l => l.Kind).OrderByDescending(g2 => g2.Count())) links.Children.Add(Ui.Muted(grp.Key + ": " + Fmt.Num(grp.Count()), 12.5).M(0, 3, 0, 0));
            foreach (var l in r.Links.Where(l => l.IsDirectory).Take(25)) links.Children.Add(Ui.Faint(l.Path, 11, true).M(0, 2, 0, 0));
            return Ui.Scroll(Ui.V(Ui.Card(s), Ui.Card(inacc), Ui.Card(links)));
        }

        void RelaunchAdmin()
        {
            if (!Dialogs.Confirm(Window.GetWindow(View), "Reabrir como administrador", "O Windows vai pedir permissão. A nova instância continua somente leitura na análise, mas consegue ler pastas restritas. A instância atual será encerrada.", "Reabrir")) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(typeof(StoragePage).Assembly.Location) { UseShellExecute = true, Verb = "runas" });
                Host.Exit();
            }
            catch (System.ComponentModel.Win32Exception) { /* o usuário recusou a elevação */ }
        }

        // ---------------- IA e desenvolvimento ----------------

        bool _aiBusy;
        FrameworkElement AiView()
        {
            var tools = Host.Services.AiTools;
            var s = new StackPanel();
            var run = Ui.Primary(_aiBusy ? "Investigando…" : tools == null ? "Investigar ferramentas de IA" : "Investigar de novo", RunAi, Icons.Robot);
            run.IsEnabled = !_aiBusy;
            s.Children.Add(Ui.Card(Ui.V(Ui.Row((Ui.V(Ui.H2("Ferramentas de IA e ambientes de desenvolvimento"),
                Ui.Faint("Detecta ChatGPT, Codex, Claude, Claude Code, Gemini, Antigravity, Cursor, VS Code, Ollama, LM Studio, Hugging Face, ComfyUI, Docker e WSL por vários sinais (programas instalados, pacotes, processos, variáveis de caminho e configurações). Lê só nomes, tamanhos e datas: o conteúdo de conversas e credenciais nunca é aberto.", 11.5, true).M(0, 2, 0, 0)), Ui.Star()), (run.VCenter(), Ui.Auto)))));
            if (tools == null) return Ui.Scroll(s);
            foreach (var t in tools)
            {
                var card = Ui.V(Ui.Row((Ui.V(Ui.T(t.Name, 15, Theme.Text, FontWeights.SemiBold), Ui.Faint(t.Vendor + (t.Running ? " · em execução" : ""), 11.5)), Ui.Star()), (Ui.Big(Fmt.Bytes(t.Total), 20), Ui.Auto)));
                var bar = new StackBar { Height = 10 };
                bar.Set(t.Locations.GroupBy(l => l.Risk).Select(g => new KeyValuePair<double, Color>(g.Sum(x => x.Alloc), Theme.RiskColor(g.Key))), t.Total);
                card.Children.Add(bar.M(0, 8, 0, 8));
                foreach (var l in t.Locations.OrderByDescending(x => x.Alloc).Take(14))
                {
                    var loc = l;
                    var row = Ui.Row((Ui.H(Ui.Dot(Theme.RiskColor(l.Risk)), Ui.T(l.Label, 12.5).M(8, 0, 0, 0)), Ui.Star()), (Ui.T(AiKindInfo.Name(l.Kind), 11.5, Theme.Text3), Ui.Px(250)), (Ui.T(Fmt.Bytes(l.Alloc), 12.5, Theme.Text, FontWeights.SemiBold), Ui.Px(90)));
                    var b = RowBorder(row);
                    b.MouseLeftButtonUp += (o, e) => ShowAi(t, loc);
                    card.Children.Add(b);
                }
                s.Children.Add(Ui.Card(card));
            }
            return Ui.Scroll(s);
        }

        void ShowAi(AiTool t, AiLocation l)
        {
            var s = Ui.V(Ui.T(t.Name + ": " + l.Label, 15, Theme.Text, FontWeights.SemiBold, true), Ui.Faint(l.Path, 11, true).M(0, 2, 0, 10),
                Ui.V(Ui.Badge(Names.Of(l.Risk), Theme.RiskColor(l.Risk)), Ui.Faint(Names.Explain(l.Risk), 11.5, true).M(0, 4, 0, 8)),
                Ui.KeyValue("Tipo de conteúdo", AiKindInfo.Name(l.Kind)), Ui.KeyValue("Espaço no disco", Fmt.Bytes(l.Alloc)), Ui.KeyValue("Arquivos", Fmt.Num(l.Files)),
                Ui.KeyValue("Modificação mais recente", Fmt.Date(l.Modified)), l.Note != null ? Ui.KeyValue("Finalidade", l.Note) : null,
                Ui.KeyValue("Evidência", l.Evidence ?? "—"), l.OfficialCleanup != null ? Ui.KeyValue("Limpeza oficial", l.OfficialCleanup) : null,
                Ui.Muted(l.Kind == AiKind.CacheRegeneravel ? "Elegível para a Limpeza segura (CHROMIUM-CACHE) com o aplicativo fechado." : "Não entra na Limpeza segura. A pasta inteira de uma ferramenta de IA nunca é descartável.", 12).M(0, 8, 0, 0),
                Ui.Btn("Abrir no Explorador", () => Ui.RevealInExplorer(l.Path), Icons.External).M(0, 10, 0, 0));
            var sig = Ui.V(Ui.T("Sinais de detecção", 12.5, Theme.Text2, FontWeights.SemiBold).M(0, 12, 0, 4));
            foreach (var x in t.Signals.Take(8)) sig.Children.Add(Ui.Faint(x, 11, true));
            s.Children.Add(sig);
            _details.Content = Ui.Scroll(Ui.Card(s));
        }

        void RunAi()
        {
            _aiBusy = true; Render();
            Task.Run(() => new AiInvestigator().Investigate()).ContinueWith(t => Post(() =>
            {
                _aiBusy = false;
                if (t.IsFaulted) Dialogs.Info(Window.GetWindow(View), "Falha na investigação", t.Exception.GetBaseException().Message);
                else { Host.Services.AiTools = t.Result; Host.Services.AiToolsTime = DateTime.Now; }
                if (_tab == "ia") Render();
            }));
        }

        // ---------------- Duplicados ----------------

        bool _dupBusy;
        string _dupStatus = "";
        List<string> _dupFolders;
        CancellationTokenSource _dupCts;

        FrameworkElement DupView()
        {
            if (_dupFolders == null)
                _dupFolders = new[] { Win32.FOLDERID_Documents, Win32.FOLDERID_Pictures, Win32.FOLDERID_Videos, Win32.FOLDERID_Music, Win32.FOLDERID_Desktop, Win32.FOLDERID_Downloads }.Select(Win32.KnownFolder).Where(p => p != null && Directory.Exists(p)).Distinct().ToList();
            var s = new StackPanel();
            var folders = new StackPanel();
            foreach (var f in _dupFolders.ToList())
            {
                var path = f;
                folders.Children.Add(Ui.Row((Ui.T(f, 12.5), Ui.Star()), (Ui.Ghost("", () => { _dupFolders.Remove(path); Render(); }, Icons.Close).Tip("Remover da busca"), Ui.Auto)));
            }
            var run = Ui.Primary(_dupBusy ? "Procurando…" : "Procurar duplicados", RunDup, Icons.Duplicate); run.IsEnabled = !_dupBusy && _dupFolders.Count > 0;
            var stop = Ui.Btn("Cancelar", () => _dupCts?.Cancel(), Icons.Stop); stop.IsEnabled = _dupBusy;
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Arquivos duplicados"),
                Ui.Faint("Igualdade comprovada por tamanho e SHA-256 do conteúdo inteiro, nunca só por nome. Arquivos de nuvem não são lidos. Nada é apagado: organize as cópias pessoais você mesmo, se quiser.", 11.5, true).M(0, 2, 0, 10),
                folders, Ui.H(Ui.Btn("Adicionar pasta", () => { var p = Dialogs.PickFolder("Pasta para procurar duplicados"); if (p != null && !_dupFolders.Contains(p)) { _dupFolders.Add(p); Render(); } }, Icons.Plus), stop.M(8, 0, 8, 0), run).M(0, 10, 0, 0),
                Ui.Faint(_dupStatus, 11.5, true).M(0, 8, 0, 0))));
            var res = Host.Services.Duplicates;
            if (res != null)
            {
                var head = Ui.V(Ui.H2(Fmt.Num(res.Groups.Count) + " grupos · " + Fmt.Bytes(res.Wasted) + " em cópias extras"),
                    Ui.Faint(Fmt.Num(res.FilesSeen) + " arquivos a partir de 1 MB examinados, " + Fmt.Num(res.FilesHashed) + " conferidos por SHA-256 (" + Fmt.Bytes(res.BytesHashed) + " lidos). " + (res.HardLinkPairs > 0 ? res.HardLinkPairs + " pares de hard links não contam como duplicados. " : "") + (res.Cancelled ? "Busca cancelada: resultado parcial." : ""), 11.5, true));
                var list = new StackPanel();
                foreach (var g in res.Groups.Take(150))
                {
                    var grp = Ui.V(Ui.Row((Ui.T(Path.GetFileName(g.Copies[0].Path), 13, Theme.Text, FontWeights.SemiBold), Ui.Star()), (Ui.T(g.Copies.Count + " cópias × " + Fmt.Bytes(g.Size), 12.5, Theme.Text2), Ui.Auto)));
                    foreach (var c in g.Copies)
                    {
                        var copy = c;
                        var line = Ui.Row((Ui.T(c.Path, 11.5, c.PreserveReason == null ? Theme.Text2 : Theme.Text3, null, true), Ui.Star()), (Ui.Faint(Fmt.DateShort(c.Modified)), Ui.Px(80)), (Ui.Ghost("", () => Ui.RevealInExplorer(copy.Path), Icons.External).Tip("Mostrar no Explorador"), Ui.Auto));
                        grp.Children.Add(line.M(10, 2, 0, 0));
                        if (c.PreserveReason != null) grp.Children.Add(Ui.Faint("Preservar: " + c.PreserveReason, 11).M(10, 0, 0, 2));
                    }
                    list.Children.Add(RowBorder(grp));
                }
                s.Children.Add(Ui.Card(Ui.V(head, list.M(0, 8, 0, 0))));
            }
            return Ui.Scroll(s);
        }

        void RunDup()
        {
            _dupBusy = true; _dupCts = new CancellationTokenSource(); _dupStatus = "Listando arquivos…"; Render();
            var folders = _dupFolders.ToList();
            var prog = new Progress<string>(m => { _dupStatus = m; });
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (o, e) => { if (_tab == "duplicados" && _dupBusy) Render(); };
            timer.Start();
            Task.Run(() => new DuplicateFinder().Find(folders, prog, _dupCts.Token)).ContinueWith(t => Post(() =>
            {
                timer.Stop(); _dupBusy = false;
                if (t.IsFaulted) _dupStatus = "Falha: " + t.Exception.GetBaseException().Message;
                else { Host.Services.Duplicates = t.Result; _dupStatus = "Concluído em " + Fmt.Date(DateTime.Now) + "."; }
                if (_tab == "duplicados") Render();
            }));
        }
    }
}
