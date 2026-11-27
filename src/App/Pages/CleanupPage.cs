using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Safety;

namespace SinaisDoPC.App
{
    /// <summary>Limpeza segura: autoteste, simulação, autorização, execução revalidada, relatório, histórico e restauração.</summary>
    public sealed class CleanupPage : PageBase
    {
        public CleanupPage(AppHost h) : base(h) { }
        public override string Key => "cleanup";
        public override string Title => "Limpeza segura";
        public override string Icon => Icons.Shield;

        readonly ContentControl _gate = new ContentControl(), _plan = new ContentControl(), _result = new ContentControl(), _history = new ContentControl();
        CleanupEngine _engine;
        CleanupMethod _method = CleanupMethod.PermanentDelete;
        string _quarantineRoot;
        bool _busy;

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Limpeza segura", "Bloqueio por padrão: só entram itens de regras verdes documentadas, e cada arquivo é revalidado no instante da operação."));
            root.Children.Add(_gate);
            root.Children.Add(_plan);
            root.Children.Add(_result);
            root.Children.Add(OfficialTools());
            root.Children.Add(_history);
            return Ui.Scroll(root);
        }

        public override void OnShow() { RenderGate(); RenderPlan(); RenderHistory(); }

        void RenderGate()
        {
            var rec = SafetyGate.LastRecord();
            bool open = SafetyGate.IsOpen;
            var s = Ui.V(Ui.Row((Ui.H(Icons.Make(open ? Icons.Check : Icons.Lock, open ? Theme.Green : Theme.Yellow, 22).M(0, 0, 10, 0),
                Ui.V(Ui.H2(open ? "Autoteste de segurança aprovado" : "Operações destrutivas bloqueadas"),
                     Ui.Faint(open ? "Aprovado em " + Fmt.Date(DateTime.Parse(rec.Str("data"), null, System.Globalization.DateTimeStyles.RoundtripKind)) + " para esta compilação exata. A análise e a simulação nunca dependem disso."
                          : "A exclusão, a quarentena e a remoção de originais migrados ficam travadas até o autoteste passar nesta versão. Ele cria arquivos fictícios numa pasta isolada, executa o motor real contra eles e confere por SHA-256 que nada protegido foi tocado.", 11.5, true))), Ui.Star()),
                (Ui.Btn(_busy ? "Executando…" : "Executar autoteste", RunSelfTest, Icons.Play).VCenter(), Ui.Auto)));
            if (rec != null)
            {
                var results = rec.Arr("resultados") ?? new List<object>();
                int ok = results.Count(r => ((Dictionary<string, object>)r).Bool("aprovado")), na = results.Count(r => ((Dictionary<string, object>)r).Bool("naoAplicavel"));
                var exp = new Expander { Header = Ui.Faint(ok + " de " + results.Count + " testes aprovados" + (na > 0 ? ", " + na + " não aplicáveis" : "") + " · ver detalhes", 12), Foreground = Theme.Text2, Margin = new Thickness(0, 8, 0, 0) };
                var list = new StackPanel();
                foreach (Dictionary<string, object> r in results)
                {
                    bool pass = r.Bool("aprovado"), notApp = r.Bool("naoAplicavel");
                    list.Children.Add(Ui.Row((Icons.Make(pass ? Icons.Check : notApp ? Icons.Info : Icons.Close, pass ? Theme.Green : notApp ? Theme.Text3 : Theme.Red, 14).M(0, 2, 8, 0), Ui.Auto),
                        (Ui.V(Ui.T(r.Str("teste"), 12.5, Theme.Text, null, true), Ui.Faint(r.Str("detalhe"), 11, true)), Ui.Star())).M(0, 3, 0, 3));
                }
                exp.Content = list;
                s.Children.Add(exp);
            }
            _gate.Content = Ui.Card(s);
        }

        void RunSelfTest()
        {
            if (_busy) return;
            _busy = true; RenderGate();
            Task.Run(() => SelfTest.RunAndRecord()).ContinueWith(t => Post(() =>
            {
                _busy = false;
                if (t.IsFaulted) Dialogs.Info(Window.GetWindow(View), "Autoteste", "Falha ao executar: " + t.Exception.GetBaseException().Message);
                else if (!t.Result.AllPassed) Dialogs.Info(Window.GetWindow(View), "Autoteste reprovado", "As operações destrutivas continuam bloqueadas.\n\n" + string.Join("\n", t.Result.Results.Where(r => !r.Passed && !r.NotApplicable).Select(r => "• " + r.Name + ": " + r.Detail)));
                RenderGate(); RenderPlan();
            }));
        }

        void RenderPlan()
        {
            var plan = Host.Services.LastPlan;
            var s = new StackPanel();
            var analyze = Ui.Primary(_busy ? "Aguarde…" : plan == null ? "Analisar e simular" : "Analisar de novo", Analyze, Icons.Search);
            analyze.IsEnabled = !_busy;
            s.Children.Add(Ui.Row((Ui.V(Ui.H2("1. Análise e simulação"), Ui.Faint("Lê os arquivos sem modificá-los e lista exatamente o que cada regra permitiria limpar, com o motivo de cada item ignorado.", 11.5, true)), Ui.Star()), (analyze.VCenter(), Ui.Auto)));
            if (plan == null) { _plan.Content = Ui.Card(s); return; }
            s.Children.Add(Ui.Faint("Simulação de " + Fmt.Date(plan.Created) + ". Se arquivos mudarem até a execução, eles serão ignorados.", 11.5).M(0, 6, 0, 8));
            foreach (var rp in plan.Rules)
            {
                var rule = rp;
                var chk = new CheckBox { IsChecked = rp.Items.Count > 0 && rp.Items.All(i => i.Selected), IsEnabled = rp.Items.Count > 0 };
                chk.Checked += (a, b) => { foreach (var i in rule.Items) i.Selected = true; RenderSummary(); };
                chk.Unchecked += (a, b) => { foreach (var i in rule.Items) i.Selected = false; RenderSummary(); };
                var head = Ui.Row((chk.VCenter().M(0, 0, 10, 0), Ui.Auto),
                    (Ui.V(Ui.H(Ui.Badge("Verde", Theme.GreenC), Ui.T(rp.Rule.Name, 14, Theme.Text, FontWeights.SemiBold).M(8, 0, 0, 0)), Ui.Faint(rp.Rule.Description, 11.5, true).M(0, 3, 0, 0)), Ui.Star()),
                    (Ui.V(Ui.Big(Fmt.Bytes(rp.Bytes), 20), Ui.Faint(Fmt.Num(rp.Items.Count) + " itens elegíveis").Right()), Ui.Auto));
                var body = new StackPanel { Margin = new Thickness(28, 8, 0, 0) };
                body.Children.Add(Ui.KeyValue("Por que é seguro", rp.Rule.Evidence));
                body.Children.Add(Ui.KeyValue("Depois da limpeza", rp.Rule.Regenerates));
                body.Children.Add(Ui.KeyValue("Pastas analisadas", rp.Roots.Count == 0 ? "nenhuma" : string.Join("\n", rp.Roots.Take(12)) + (rp.Roots.Count > 12 ? "\n… e mais " + (rp.Roots.Count - 12) : "")));
                foreach (var b in rp.BlockedRoots.Take(10)) body.Children.Add(Ui.T("Bloqueado: " + b.Key + " — " + b.Value, 12, Theme.Yellow, null, true).M(0, 2, 0, 2));
                var reasons = rp.SkipReasons().OrderByDescending(k => k.Value).Take(8).ToList();
                if (reasons.Count > 0)
                {
                    body.Children.Add(Ui.T("Ignorados por segurança: " + Fmt.Num(rp.Skipped.Count), 12.5, Theme.Text2, FontWeights.SemiBold).M(0, 6, 0, 2));
                    foreach (var r in reasons) body.Children.Add(Ui.Faint(Fmt.Num(r.Value) + " × " + r.Key, 11, true));
                }
                if (rp.Items.Count > 0)
                {
                    var exp = new Expander { Header = Ui.Faint("Ver os itens elegíveis (" + Fmt.Num(rp.Items.Count) + ")", 12), Foreground = Theme.Text2 };
                    exp.Expanded += (a, b) =>
                    {
                        var list = new StackPanel();
                        foreach (var it in rule.Items.OrderByDescending(x => x.Id.AllocSize).Take(300))
                        {
                            var item = it;
                            var c = new CheckBox { IsChecked = it.Selected, Content = new TextBlock { Text = it.Path + "  ·  " + Fmt.Bytes(it.Id.AllocSize) + "  ·  " + Fmt.DateShort(DateTime.FromFileTime(it.Id.LastWrite)), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = Theme.Text2 } };
                            c.Checked += (x, y) => { item.Selected = true; RenderSummary(); };
                            c.Unchecked += (x, y) => { item.Selected = false; RenderSummary(); };
                            list.Children.Add(c.M(0, 2, 0, 2));
                        }
                        if (rule.Items.Count > 300) list.Children.Add(Ui.Faint("Mostrando os 300 maiores; os demais seguem a seleção da regra."));
                        exp.Content = list;
                    };
                    body.Children.Add(exp.M(0, 6, 0, 0));
                }
                s.Children.Add(new Border { Child = Ui.V(head, body), BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 12) });
            }
            s.Children.Add(_summary);
            _plan.Content = Ui.Card(s);
            RenderSummary();
        }

        readonly ContentControl _summary = new ContentControl();

        void RenderSummary()
        {
            var plan = Host.Services.LastPlan;
            if (plan == null) return;
            var s = new StackPanel();
            s.Children.Add(Ui.H2("2. Autorização e execução").M(0, 6, 0, 4));
            s.Children.Add(Ui.Faint("Selecionados: " + Fmt.Num(plan.SelectedItems) + " itens, " + Fmt.Bytes(plan.SelectedBytes) + " (estimativa; o resultado real aparece depois).", 12).M(0, 0, 0, 8));
            var others = VolumeInfo.LocalVolumes().Where(v => v.Kind == "Fixo" && !v.IsCloudVirtual && !plan.Rules.SelectMany(r => r.Items).Any(i => i.Path.StartsWith(v.Root, StringComparison.OrdinalIgnoreCase)) && (long)v.Free > plan.SelectedBytes + (1L << 30)).ToList();
            var methods = new WrapPanel();
            methods.Children.Add(Ui.Pill("Excluir permanentemente", "method", _method == CleanupMethod.PermanentDelete, () => { _method = CleanupMethod.PermanentDelete; RenderSummary(); }));
            var q = Ui.Pill("Quarentena em outro volume", "method", _method == CleanupMethod.Quarantine, () => { _method = CleanupMethod.Quarantine; _quarantineRoot = others.FirstOrDefault()?.Root; RenderSummary(); });
            q.IsEnabled = others.Count > 0;
            methods.Children.Add(q);
            methods.Children.Add(Ui.Pill("Mover para a Lixeira", "method", _method == CleanupMethod.RecycleBin, () => { _method = CleanupMethod.RecycleBin; RenderSummary(); }));
            s.Children.Add(methods);
            string explain = _method == CleanupMethod.PermanentDelete ? "Libera o espaço de verdade. Não há como o Sinais do PC recuperar os arquivos depois."
                : _method == CleanupMethod.Quarantine ? (others.Count == 0 ? "Indisponível: não há outro volume com espaço suficiente. Quarentena no mesmo disco não liberaria espaço." : "Copia para " + _quarantineRoot + ", confere por SHA-256 e só então remove o original. Restaurável pelo histórico abaixo.")
                : "Reversível, mas o espaço só é liberado quando você esvaziar a Lixeira. Por isso o espaço liberado informado será zero.";
            s.Children.Add(Ui.Muted(explain, 12).M(0, 2, 0, 10));
            var exec = Ui.Danger("Executar " + Fmt.Num(plan.SelectedItems) + " itens", Execute, Icons.Shield);
            exec.IsEnabled = !_busy && plan.SelectedItems > 0 && SafetyGate.IsOpen && !(_method == CleanupMethod.Quarantine && others.Count == 0);
            s.Children.Add(Ui.H(exec, Ui.Faint(SafetyGate.IsOpen ? "" : "Execute o autoteste para liberar.", 11.5).VCenter().M(10, 0, 0, 0)));
            _summary.Content = s;
        }

        void Analyze()
        {
            _busy = true; RenderPlan();
            _engine = Host.Services.NewCleanupEngine();
            var engine = _engine;
            Task.Run(() => engine.Analyze()).ContinueWith(t => Post(() =>
            {
                _busy = false;
                if (t.IsFaulted) Dialogs.Info(Window.GetWindow(View), "Análise", "Falha: " + t.Exception.GetBaseException().Message);
                else Host.Services.LastPlan = t.Result;
                RenderPlan();
            }));
        }

        void Execute()
        {
            var plan = Host.Services.LastPlan;
            if (plan == null || _engine == null) return;
            string body = Fmt.Num(plan.SelectedItems) + " arquivos, cerca de " + Fmt.Bytes(plan.SelectedBytes) + ", das regras: " + string.Join(", ", plan.Rules.Where(r => r.Items.Any(i => i.Selected)).Select(r => r.Rule.Id)) + ".\n\nAntes de cada arquivo o aplicativo confere de novo identidade, tamanho, data, uso por outros programas, links e proteções. O que não passar é ignorado.";
            bool ok = _method == CleanupMethod.PermanentDelete
                ? Dialogs.Confirm(Window.GetWindow(View), "Excluir permanentemente?", body, "Excluir permanentemente", "Entendo que estes arquivos serão excluídos permanentemente e que o Sinais do PC não poderá recuperá-los.", true)
                : Dialogs.Confirm(Window.GetWindow(View), _method == CleanupMethod.Quarantine ? "Mover para a quarentena?" : "Mover para a Lixeira?", body, "Confirmar");
            if (!ok) return;
            _busy = true; RenderSummary();
            var method = _method; var qroot = _quarantineRoot; var engine = _engine;
            Task.Run(() => engine.Execute(plan, method, qroot, Host.Services.Audit)).ContinueWith(t => Post(() =>
            {
                _busy = false;
                Host.Services.LastPlan = null;
                if (t.IsFaulted) { _result.Content = Ui.Card(Ui.Muted("A operação foi interrompida por um erro: " + t.Exception.GetBaseException().Message + ". Itens não processados não foram tocados.")); RenderPlan(); return; }
                ShowReport(t.Result);
                if (t.Result.Failed > 0) Host.Services.Alerts.Raise(new Core.Alerts.Alert { Type = "limpeza", Key = t.Result.OperationId, Title = "Limpeza com problemas", Text = t.Result.Failed + " itens falharam; nada foi forçado. Veja o relatório.", Warning = true });
                RenderPlan(); RenderHistory();
            }));
        }

        void ShowReport(CleanupReport r)
        {
            var s = Ui.V(Ui.H2("3. Resultado real"));
            var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            wp.Children.Add(Ui.V(Ui.Faint("Concluídos"), Ui.Big(Fmt.Num(r.Done), 22, Theme.Green)).M(0, 0, 30, 0));
            wp.Children.Add(Ui.V(Ui.Faint("Ignorados"), Ui.Big(Fmt.Num(r.Skipped), 22, Theme.Yellow)).M(0, 0, 30, 0));
            wp.Children.Add(Ui.V(Ui.Faint("Falhas"), Ui.Big(Fmt.Num(r.Failed), 22, r.Failed > 0 ? Theme.Red : Theme.Text)).M(0, 0, 30, 0));
            wp.Children.Add(Ui.V(Ui.Faint("Espaço liberado (soma dos arquivos)"), Ui.Big(Fmt.Bytes(r.FreedBytes), 22, Theme.Accent)).M(0, 0, 30, 0));
            s.Children.Add(wp);
            foreach (var v in r.VolumeFreeBefore.Keys)
            {
                long a = r.VolumeFreeBefore[v], b = r.VolumeFreeAfter.TryGetValue(v, out var x) ? x : a;
                s.Children.Add(Ui.Muted("Espaço livre em " + v + ": " + Fmt.Bytes(a) + " → " + Fmt.Bytes(b) + " (" + (b - a >= 0 ? "+" : "") + Fmt.Bytes(b - a) + "; outros programas também gravam e apagam durante a operação)", 12));
            }
            foreach (var g in r.Items.Where(i => i.Result.Outcome != OpOutcome.Done).GroupBy(i => i.Result.Reason).OrderByDescending(g => g.Count()).Take(10))
                s.Children.Add(Ui.Faint(g.Count() + " × " + g.Key, 11.5, true).M(0, 3, 0, 0));
            s.Children.Add(Ui.Faint("Operação " + r.OperationId + " registrada no histórico de auditoria.", 11.5).M(0, 8, 0, 0));
            _result.Content = Ui.Card(s);
        }

        FrameworkElement OfficialTools()
        {
            var s = Ui.V(Ui.H2("Ferramentas oficiais"), Ui.Faint("Para áreas do Windows que exigem privilégios ou serviços (Windows Update, instalações anteriores, despejos do sistema), o Sinais do PC não apaga nada: use as ferramentas da Microsoft.", 11.5, true).M(0, 2, 0, 8));
            s.Children.Add(Ui.H(Ui.Btn("Sensor de Armazenamento", () => Ui.OpenUri("ms-settings:storagesense"), Icons.External), Ui.Btn("Limpeza de Disco", () => Ui.OpenUri("cleanmgr.exe"), Icons.External).M(8, 0, 0, 0)));
            s.Children.Add(Ui.T("Comandos oficiais de caches de desenvolvimento e IA", 13, Theme.Text2, FontWeights.SemiBold).M(0, 14, 0, 4));
            s.Children.Add(Ui.Faint("O aplicativo não executa estes comandos. Copie e rode você mesmo, se quiser, depois de entender o que cada um remove.", 11.5, true));
            foreach (var c in new[]
            {
                ("npm cache clean --force", "Remove o cache de pacotes do npm (baixados de novo quando necessário)."),
                ("pip cache purge", "Remove o cache de pacotes do pip."),
                ("uv cache clean", "Remove o cache do uv."),
                ("dotnet nuget locals all --clear", "Remove os caches locais do NuGet (requer o SDK .NET)."),
                ("hf cache ls", "Lista o cache do Hugging Face; para remover use hf cache rm <repositório>."),
                ("ollama list", "Lista os modelos do Ollama; para remover use ollama rm <modelo>."),
                ("docker system df", "Mostra o uso do Docker; docker system prune remove itens sem uso (revise antes: remove contêineres parados)."),
            })
            {
                var cmd = c.Item1;
                s.Children.Add(Ui.Row((Ui.V(Ui.T(cmd, 12.5, Theme.Text).Tip(c.Item2), Ui.Faint(c.Item2, 11, true)), Ui.Star()), (Ui.Ghost("Copiar", () => Ui.Copy(cmd), Icons.Copy), Ui.Auto)).M(0, 4, 0, 4));
                ((TextBlock)((StackPanel)((Grid)s.Children[s.Children.Count - 1]).Children[0]).Children[0]).FontFamily = Theme.Mono;
            }
            return Ui.Card(s);
        }

        void RenderHistory()
        {
            List<AuditOperation> ops;
            try { ops = Host.Services.Audit.ReadAll(); } catch (Exception ex) { _history.Content = Ui.Card(Ui.Muted("Histórico indisponível: " + ex.Message)); return; }
            var s = Ui.V(Ui.H2("Histórico de operações"), Ui.Faint("Data, arquivos, caminhos originais, regras, espaço recuperado, erros, itens ignorados e possibilidade de restauração. Guardado em " + AppPaths.AuditDir, 11.5, true).M(0, 2, 0, 8));
            if (ops.Count == 0) s.Children.Add(Ui.Muted("Nenhuma operação ainda."));
            foreach (var op in ops.Take(30))
            {
                var o = op;
                var head = Ui.Row((Ui.V(Ui.T(Fmt.Date(op.Started) + " · " + MethodName(op.Method) + " · " + op.Status, 13, Theme.Text, FontWeights.SemiBold), Ui.Faint("Regras: " + string.Join(", ", op.Rules) + " · " + op.Done + " concluídos, " + op.Skipped + " ignorados, " + op.Failed + " falhas", 11.5)), Ui.Star()),
                    (Ui.T(Fmt.Bytes(op.FreedBytes), 13.5, Theme.Accent, FontWeights.SemiBold), Ui.Px(100)));
                var exp = new Expander { Header = head, Foreground = Theme.Text2, Margin = new Thickness(0, 4, 0, 4) };
                exp.Expanded += (a, b) =>
                {
                    var list = new StackPanel { Margin = new Thickness(18, 4, 0, 0) };
                    foreach (var it in o.Items.Take(300))
                        list.Children.Add(Ui.Faint((it.Str("resultado") == "Done" ? "[concluído] " : it.Str("resultado") == "Skipped" ? "[ignorado] " : "[falha] ") + it.Str("caminho") + " — " + it.Str("motivo") + (it.Bool("restauravel") ? " (restaurável)" : ""), 11, true));
                    if (o.Method == "Quarantine" && o.Items.Any(i => i.Str("quarentena") != null && i.Str("resultado") == "Done"))
                        list.Children.Add(Ui.Btn("Restaurar desta quarentena", () => Restore(o), Icons.Restore).M(0, 8, 0, 0));
                    if (o.Method == "RecycleBin") list.Children.Add(Ui.Faint("Itens enviados à Lixeira podem ser restaurados pela própria Lixeira do Windows.", 11.5).M(0, 6, 0, 0));
                    if (o.Method == "PermanentDelete") list.Children.Add(Ui.Faint("Exclusão permanente: o Sinais do PC não tem como restaurar estes arquivos.", 11.5).M(0, 6, 0, 0));
                    exp.Content = list;
                };
                s.Children.Add(exp);
            }
            _history.Content = Ui.Card(s);
        }

        static string MethodName(string m) => m == "Quarantine" ? "quarentena" : m == "RecycleBin" ? "Lixeira" : m == "PermanentDelete" ? "exclusão permanente" : m;

        void Restore(AuditOperation op)
        {
            if (!Dialogs.Confirm(Window.GetWindow(View), "Restaurar da quarentena", "Os arquivos voltam ao caminho original só se ele estiver livre; nada é sobrescrito. Cada arquivo é conferido por SHA-256. As cópias da quarentena são mantidas.", "Restaurar")) return;
            var items = op.Items.Where(i => i.Str("resultado") == "Done" && i.Str("quarentena") != null).ToList();
            Task.Run(() =>
            {
                int ok = 0; var notes = new List<string>();
                foreach (var it in items)
                {
                    var r = SafeFileOps.Restore(it.Str("quarentena"), it.Str("caminho"), it.Str("sha256"));
                    Host.Services.Audit.LogRestore(op.Id, it.Str("caminho"), r);
                    if (r.Outcome == OpOutcome.Done) ok++; else notes.Add(it.Str("caminho") + ": " + r.Reason);
                }
                return ok + " de " + items.Count + " arquivos restaurados.\n" + string.Join("\n", notes.Take(30));
            }).ContinueWith(t => Post(() => { Dialogs.Info(Window.GetWindow(View), "Restauração", t.IsFaulted ? t.Exception.GetBaseException().Message : t.Result); RenderHistory(); }));
        }
    }
}
