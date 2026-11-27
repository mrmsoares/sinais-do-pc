using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Cloud;
using SinaisDoPC.Core.Safety;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    /// <summary>Meu Espaço na Nuvem: Google Drive para computador, estrutura organizada e migração com conferência.</summary>
    public sealed class CloudPage : PageBase
    {
        public CloudPage(AppHost h) : base(h) { }
        public override string Key => "cloud";
        public override string Title => "Meu Espaço na Nuvem";
        public override string Icon => Icons.Cloud;

        readonly ContentControl _status = new ContentControl(), _quota = new ContentControl(), _org = new ContentControl(), _mig = new ContentControl();
        DriveStatus _drive;
        MigrationJob _job;
        string _busy;
        CancellationTokenSource _cts;

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Meu Espaço na Nuvem", "O Google Drive como extensão organizada do computador, usando o aplicativo oficial Google Drive para computador.",
                Ui.Btn("Atualizar", Detect, Icons.Refresh)));
            root.Children.Add(_status); root.Children.Add(_quota); root.Children.Add(Modes()); root.Children.Add(_org); root.Children.Add(_mig);
            return Ui.Scroll(root);
        }

        public override void OnShow() { if (_drive == null) Detect(); else RenderAll(); }

        void Detect()
        {
            _status.Content = Ui.Card(Ui.Muted("Verificando o Google Drive para computador e medindo o cache…"));
            Task.Run(() => GoogleDrive.Detect(true)).ContinueWith(t => Post(() =>
            {
                if (t.IsFaulted) { _status.Content = Ui.Card(Ui.Muted("Falha: " + t.Exception.GetBaseException().Message)); return; }
                _drive = t.Result; Host.Services.Drive = _drive; RenderAll();
            }));
        }

        void RenderAll() { RenderStatus(); RenderQuota(); RenderOrg(); RenderMigration(); }

        void RenderStatus()
        {
            var d = _drive;
            var s = Ui.V(Ui.H2("Google Drive para computador"));
            if (!d.Installed)
            {
                s.Children.Add(Ui.Muted("Não encontrado neste computador. Instale o Google Drive para computador (aplicativo oficial do Google) para usar este módulo; o Sinais do PC não cria um mecanismo de sincronização próprio.", 12.5).M(0, 6, 0, 0));
                _status.Content = Ui.Card(s); return;
            }
            var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
            wp.Children.Add(Stat("Situação", d.Running ? "em execução" : "parado"));
            wp.Children.Add(Stat("Versão", d.Version ?? "—"));
            wp.Children.Add(Stat("Modo", d.StreamingMode ? "transmissão (streaming)" : d.PossibleMirrorFolders.Count > 0 ? "espelhamento (provável)" : "não identificado"));
            wp.Children.Add(Stat("Unidade", d.MountRoot ?? "—"));
            wp.Children.Add(Stat("Cache local", d.CacheBytes.HasValue ? Fmt.Bytes(d.CacheBytes.Value) : "—"));
            wp.Children.Add(Stat("Contas", d.Accounts > 0 ? d.Accounts.ToString() : "—"));
            s.Children.Add(wp);
            s.Children.Add(Ui.KeyValue("Meu Drive", d.MyDrivePath ?? "não encontrado"));
            if (d.OtherComputersPath != null) s.Children.Add(Ui.KeyValue("Outros computadores", d.OtherComputersPath));
            s.Children.Add(Ui.KeyValue("Pasta do cache", d.CachePath + " (" + d.CachePathSource + ")"));
            foreach (var m in d.PossibleMirrorFolders) s.Children.Add(Ui.KeyValue("Possível pasta espelhada", m + " (inferido pelo nome)"));
            s.Children.Add(Ui.T("O cache do Google Drive é protegido: pode conter alterações ainda não enviadas. O Sinais do PC nunca o limpa.", 12, Theme.Yellow, null, true).M(0, 8, 0, 4));
            foreach (var n in d.Notes) s.Children.Add(Ui.Faint(n, 11.5, true).M(0, 2, 0, 0));
            s.Children.Add(Ui.Faint("Arquivos aguardando sincronização e progresso das transferências: o Google Drive para computador não oferece interface oficial para outros programas lerem isso. Consulte clicando no ícone do Google Drive na bandeja do Windows.", 11.5, true).M(0, 6, 0, 0));
            if (d.MyDrivePath != null) s.Children.Add(Ui.Btn("Abrir o Meu Drive no Explorador", () => Ui.RevealInExplorer(d.MyDrivePath), Icons.External).M(0, 10, 0, 0));
            _status.Content = Ui.Card(s);
        }

        static FrameworkElement Stat(string k, string v) => Ui.V(Ui.Faint(k), Ui.T(v, 14, Theme.Text, FontWeights.SemiBold)).M(0, 0, 26, 6);

        void RenderQuota()
        {
            var api = Host.Services.DriveApi;
            var s = Ui.V(Ui.H2("Espaço na conta Google"));
            if (!api.Configured)
            {
                s.Children.Add(Ui.Muted("O espaço da conta só pode ser lido pela API oficial do Google Drive (o Windows informa para a unidade do Drive o espaço do disco local, não a cota). A conexão é opcional e só lê metadados. Configure em Configurações e segurança.", 12.5).M(0, 6, 0, 0));
                s.Children.Add(Ui.Btn("Configurar a API do Google Drive", () => Host.Main?.Navigate("settings"), Icons.Sliders).M(0, 8, 0, 0));
                _quota.Content = Ui.Card(s); return;
            }
            s.Children.Add(Ui.Muted("Consultando…"));
            _quota.Content = Ui.Card(s);
            api.QuotaAsync().ContinueWith(t => Post(() =>
            {
                var c = Ui.V(Ui.H2("Espaço na conta Google"));
                if (t.IsFaulted) c.Children.Add(Ui.Muted("Não foi possível consultar: " + t.Exception.GetBaseException().Message));
                else
                {
                    var q = t.Result;
                    var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                    wp.Children.Add(Stat("Limite", q.Limit.HasValue ? Fmt.Bytes(q.Limit.Value) : "ilimitado"));
                    wp.Children.Add(Stat("Usado no total", Fmt.Bytes(q.Usage)));
                    wp.Children.Add(Stat("Usado no Drive", Fmt.Bytes(q.UsageInDrive)));
                    wp.Children.Add(Stat("Na lixeira do Drive", Fmt.Bytes(q.UsageInTrash)));
                    if (q.Limit.HasValue) wp.Children.Add(Stat("Disponível", Fmt.Bytes(q.Limit.Value - q.Usage)));
                    c.Children.Add(wp);
                    if (q.Limit.HasValue) c.Children.Add(Ui.Meter(100.0 * q.Usage / Math.Max(1, q.Limit.Value), Theme.BlueC, 8).M(0, 6, 0, 0));
                    c.Children.Add(Ui.Faint("Fonte: API do Google Drive (about.get, storageQuota). O total inclui Gmail e Google Fotos.", 11.5).M(0, 6, 0, 0));
                }
                _quota.Content = Ui.Card(c);
            }));
        }

        FrameworkElement Modes()
        {
            var s = Ui.V(Ui.H2("Modos de armazenamento"), Ui.Faint("Controlados pelo próprio Google Drive para computador. Não há interface oficial para outro programa alterar isso, então o Sinais do PC mostra onde fazer.", 11.5, true).M(0, 2, 0, 8));
            foreach (var m in new[]
            {
                ("Somente na nuvem", "O arquivo fica no Google Drive e aparece no Explorador sem cópia permanente no disco. Abrir o arquivo gera cache local temporário e exige internet."),
                ("Nuvem + cópia local", "O arquivo fica no Google Drive e também no computador, disponível sem internet."),
                ("Somente local", "O arquivo fica no computador, fora das pastas do Google Drive, sem transferência."),
            })
                s.Children.Add(Ui.V(Ui.T(m.Item1, 13.5, Theme.Text, FontWeights.SemiBold), Ui.Faint(m.Item2, 11.5, true)).M(0, 4, 0, 6));
            s.Children.Add(Ui.Muted("Para mudar o modo de um arquivo ou pasta no modo streaming: no Explorador de Arquivos, clique com o botão direito no item dentro do Google Drive, escolha \"Acesso off-line\" e depois \"Disponível off-line\" (ou volte para somente on-line). A opção geral de transmitir ou espelhar fica nas preferências do Google Drive para computador.", 12).M(0, 4, 0, 0));
            s.Children.Add(Ui.Faint("Fonte: Central de Ajuda do Google Drive (support.google.com/drive, artigos 13401938 e 2375012), acesso em 26/11/2026.", 11).M(0, 4, 0, 0));
            return Ui.Card(s);
        }

        void RenderOrg()
        {
            var s = Ui.V(Ui.H2("Estrutura organizada no Meu Drive"), Ui.Faint("Cria as pastas de categoria que ainda não existem. Nunca renomeia, move ou apaga nada. Fica acessível pelo Explorador, dentro do Meu Drive.", 11.5, true).M(0, 2, 0, 8));
            var name = Ui.Input(Host.Settings.DriveRootFolder, 340);
            var cats = Ui.Input(string.Join("; ", Host.Settings.DriveCategories), double.NaN);
            s.Children.Add(Ui.Row((Ui.Faint("Pasta principal"), Ui.Px(140)), (name, Ui.Star())).M(0, 0, 0, 6));
            s.Children.Add(Ui.Row((Ui.Faint("Categorias (separe por ;)"), Ui.Px(140)), (cats, Ui.Star())).M(0, 0, 0, 8));
            var log = new StackPanel();
            var btn = Ui.Primary("Criar estrutura", () =>
            {
                try
                {
                    Host.Settings.DriveRootFolder = name.Text.Trim();
                    Host.Settings.DriveCategories = cats.Text.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    Host.Settings.Save();
                    log.Children.Clear();
                    foreach (var l in GoogleDrive.CreateStructure(_drive?.MyDrivePath, Host.Settings.DriveRootFolder, Host.Settings.DriveCategories)) log.Children.Add(Ui.Faint(l, 11.5, true));
                    RenderMigration();
                }
                catch (Exception ex) { log.Children.Clear(); log.Children.Add(Ui.T(ex.Message, 12, Theme.Yellow, null, true)); }
            }, Icons.Folder);
            btn.IsEnabled = _drive?.MyDrivePath != null;
            s.Children.Add(btn);
            if (_drive?.MyDrivePath == null) s.Children.Add(Ui.Faint("Disponível quando o Meu Drive estiver montado pelo Google Drive para computador.", 11.5).M(0, 6, 0, 0));
            s.Children.Add(log.M(0, 8, 0, 0));
            _org.Content = Ui.Card(s);
        }

        // ---------------- Migração ----------------

        void RenderMigration()
        {
            var s = Ui.V(Ui.H2("Assistente de migração"), Ui.Faint("Copia arquivos pessoais para o Meu Drive e só considera seguro remover o original depois de: cópia conferida por SHA-256, envio confirmado e soma de verificação igual na nuvem (API do Google Drive), cópia de segurança independente conferida e uma nova autorização sua. Se algo não puder ser comprovado, o original fica intacto.", 11.5, true).M(0, 2, 0, 10));
            var root = _drive?.MyDrivePath == null ? null : Path.Combine(_drive.MyDrivePath, Host.Settings.DriveRootFolder);
            if (root == null) { s.Children.Add(Ui.Muted("Disponível quando o Meu Drive estiver montado.")); _mig.Content = Ui.Card(s); return; }
            s.Children.Add(Candidates());
            var dests = new WrapPanel();
            string dest = null;
            foreach (var c in Host.Settings.DriveCategories)
            {
                var p = Path.Combine(root, c);
                if (!Directory.Exists(p)) continue;
                if (dest == null) dest = p;
                dests.Children.Add(Ui.Pill(c, "migdest", dest == p, () => dest = p));
            }
            if (dests.Children.Count == 0) { s.Children.Add(Ui.Muted("Crie a estrutura organizada acima para escolher um destino.")); _mig.Content = Ui.Card(s); return; }
            s.Children.Add(Ui.Faint("Destino:").M(0, 8, 0, 2)); s.Children.Add(dests);
            s.Children.Add(Ui.H(Ui.Primary("Nova migração: escolher pasta", () =>
            {
                var src = Dialogs.PickFolder("Pasta pessoal que será copiada para o Google Drive");
                if (src == null || dest == null) return;
                var eng = NewEngine();
                _busy = "Inventariando…"; RenderJob();
                Task.Run(() => eng.Inventory(new[] { src }, dest, _drive.MyDrivePath)).ContinueWith(t => Post(() => { _busy = null; _job = t.IsFaulted ? null : t.Result; if (t.IsFaulted) Dialogs.Info(Window.GetWindow(View), "Inventário", t.Exception.GetBaseException().Message); RenderJob(); }));
            }, Icons.Upload)).M(0, 8, 0, 0));
            var jobs = MigrationJob.All();
            if (jobs.Count > 0)
            {
                s.Children.Add(Ui.Faint("Migrações salvas (retomáveis):").M(0, 12, 0, 2));
                var wp = new WrapPanel();
                foreach (var j in jobs.Take(8)) { var job = j; wp.Children.Add(Ui.Pill(Fmt.Date(j.Created) + " · " + j.Items.Count + " itens", "migjob", _job?.Id == j.Id, () => { _job = job; NewEngine().Resume(_job, new LocalTarget(_drive.CachePath ?? _drive.MyDrivePath)); RenderJob(); })); }
                s.Children.Add(wp);
            }
            s.Children.Add(_jobView);
            _mig.Content = Ui.Card(s);
            RenderJob();
        }

        readonly ContentControl _jobView = new ContentControl();

        MigrationEngine NewEngine() => new MigrationEngine { EmergencyMode = () => Host.Services.History.EmergencyMode };

        /// <summary>Sugestões: pastas pessoais grandes da última análise (nunca programas, jogos, bancos de dados ou VMs).</summary>
        FrameworkElement Candidates()
        {
            var s = new StackPanel();
            var session = Host.Storage.All().FirstOrDefault(x => x.Result.IsVolumeRoot);
            if (session == null) { s.Children.Add(Ui.Faint("Rode a Análise de armazenamento para ver sugestões de pastas pessoais que podem ir para a nuvem.", 11.5)); return s; }
            var cands = session.Result.AllDirs().Where(d => d.Class?.Rule != null && d.Class.Rule.Transferable && !d.Class.Inherited).OrderByDescending(d => d.Alloc).Take(8).ToList();
            s.Children.Add(Ui.T("Sugestões da última análise (dados pessoais transferíveis):", 12.5, Theme.Text2, FontWeights.SemiBold));
            foreach (var d in cands) s.Children.Add(Ui.Row((Ui.T(d.Class.Rule.Label + " — " + d.FullPath, 12, Theme.Text2, null, true), Ui.Star()), (Ui.T(Fmt.Bytes(d.Alloc), 12.5, Theme.Text), Ui.Px(100))).M(0, 2, 0, 2));
            s.Children.Add(Ui.Faint("Estimativa de espaço potencialmente recuperável no computador: só depois da conferência e da remoção do original, e apenas se os arquivos ficarem \"somente na nuvem\".", 11, true).M(0, 4, 0, 0));
            return s;
        }

        void RenderJob()
        {
            if (_busy != null) { _jobView.Content = Ui.Muted(_busy).M(0, 10, 0, 0); return; }
            if (_job == null) { _jobView.Content = null; return; }
            var j = _job;
            var s = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            s.Children.Add(Ui.T("Migração " + j.Id + " → " + j.DestRoot, 13.5, Theme.Text, FontWeights.SemiBold, true));
            var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            foreach (MigState st in Enum.GetValues(typeof(MigState)))
            {
                int n = j.Count(st);
                if (n > 0) wp.Children.Add(Stat(StateName(st), n + " · " + Fmt.Bytes(j.Bytes(st))));
            }
            s.Children.Add(wp);
            var api = Host.Services.DriveApi;
            var target = new LocalTarget(_drive.CachePath ?? _drive.MyDrivePath);
            var copy = Ui.Primary("2. Copiar próximo lote (até 2 GB)", () => RunAsync("Copiando…", ct => NewEngine().CopyBatch(j, target, null, ct)), Icons.Upload);
            copy.IsEnabled = j.Count(MigState.Pendente) > 0;
            var verify = Ui.Btn("3. Conferir envio e integridade na nuvem", () => RunAsync("Consultando o Google Drive…", ct => { NewEngine().VerifyCloudAsync(j, new DriveApiVerifier(api), ct).Wait(); return 0; }), Icons.Check);
            verify.IsEnabled = api.Configured && (j.Count(MigState.Copiado) + j.Count(MigState.NaNuvemSemHash)) > 0;
            var backup = Ui.Btn("6. Conferir cópia de segurança", () =>
            {
                var b = Dialogs.PickFolder("Pasta de uma cópia de segurança independente (ex.: disco externo) com a mesma estrutura dos arquivos migrados");
                if (b != null) RunAsync("Conferindo a cópia de segurança…", ct => { NewEngine().VerifyBackup(j, b, null, ct); return 0; });
            }, Icons.Shield);
            backup.IsEnabled = j.Count(MigState.Conferido) > 0;
            var remove = Ui.Danger("7. Mover originais conferidos para a Lixeira", () =>
            {
                if (!Dialogs.Confirm(Window.GetWindow(View), "Remover originais conferidos?", j.Count(MigState.BackupConferido) + " arquivos (" + Fmt.Bytes(j.Bytes(MigState.BackupConferido)) + ") estão conferidos na nuvem e na cópia de segurança. Cada um será relido e conferido por SHA-256 antes de ir para a Lixeira. O espaço só é liberado quando você esvaziar a Lixeira.", "Mover para a Lixeira", "Confirmo que conferi o relatório e autorizo mover estes originais para a Lixeira.", true)) return;
                RunAsync("Movendo originais conferidos…", ct => { NewEngine().RecycleOriginals(j, true); return 0; });
            }, Icons.Restore);
            remove.IsEnabled = j.Count(MigState.BackupConferido) > 0 && SafetyGate.IsOpen;
            var stop = Ui.Btn("Parar", () => _cts?.Cancel(), Icons.Stop);
            s.Children.Add(new WrapPanel { Children = { copy.M(0, 0, 8, 8), verify.M(0, 0, 8, 8), backup.M(0, 0, 8, 8), remove.M(0, 0, 8, 8), stop.M(0, 0, 8, 8) } });
            if (!api.Configured) s.Children.Add(Ui.Faint("Sem a API do Google Drive conectada, o envio não pode ser comprovado: os originais ficam preservados (etapas 3 a 7 bloqueadas).", 11.5, true));
            if (!SafetyGate.IsOpen) s.Children.Add(Ui.Faint("A etapa 7 também exige o autoteste de segurança aprovado (Limpeza segura).", 11.5, true));
            var exp = new Expander { Header = Ui.Faint("Relatório de verificação por arquivo", 12), Foreground = Theme.Text2 };
            exp.Expanded += (a, b) =>
            {
                var list = new StackPanel();
                foreach (var it in j.Items.Take(400)) list.Children.Add(Ui.Faint("[" + StateName(it.State) + "] " + it.Rel + " · " + Fmt.Bytes(it.Size) + (it.Note != null ? " — " + it.Note : ""), 11, true));
                foreach (var l in j.Log.Skip(Math.Max(0, j.Log.Count - 20))) list.Children.Add(Ui.Faint(l, 11, true));
                exp.Content = list;
            };
            s.Children.Add(exp.M(0, 6, 0, 0));
            _jobView.Content = s;
        }

        void RunAsync(string label, Func<CancellationToken, int> work)
        {
            _busy = label; _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            RenderJob();
            Task.Run(() => work(ct)).ContinueWith(t => Post(() =>
            {
                _busy = null;
                if (t.IsFaulted) Dialogs.Info(Window.GetWindow(View), "Migração", t.Exception.GetBaseException().Message);
                if (_job != null && _job.Count(MigState.Pendente) == 0 && _job.Count(MigState.Copiado) > 0)
                    Host.Services.Alerts.Raise(new Core.Alerts.Alert { Type = "transferencia", Key = _job.Id, Title = "Cópia para o Google Drive concluída", Text = _job.Count(MigState.Copiado) + " arquivos copiados e conferidos localmente. O envio para a nuvem é feito pelo Google Drive." });
                if (_job != null && _job.Count(MigState.Divergente) > 0)
                    Host.Services.Alerts.Raise(new Core.Alerts.Alert { Type = "drive-divergencia", Key = _job.Id, Title = "Divergência no Google Drive", Text = _job.Count(MigState.Divergente) + " arquivos na nuvem não conferem com o original. Os originais foram preservados.", Warning = true });
                RenderJob();
            }));
        }

        static string StateName(MigState s) => s switch
        {
            MigState.Pendente => "Pendentes", MigState.Bloqueado => "Bloqueados", MigState.Conflito => "Conflitos", MigState.Copiado => "Copiados (aguardando nuvem)",
            MigState.NaNuvemSemHash => "Na nuvem sem soma", MigState.Conferido => "Conferidos na nuvem", MigState.Divergente => "Divergentes",
            MigState.BackupConferido => "Nuvem e backup conferidos", MigState.OriginalNaLixeira => "Originais na Lixeira", _ => "Falhas",
        };
    }
}
