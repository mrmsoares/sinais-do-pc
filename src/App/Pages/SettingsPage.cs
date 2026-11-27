using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Safety;
using SinaisDoPC.Core.Settings;

namespace SinaisDoPC.App
{
    public sealed class SettingsPage : PageBase
    {
        public SettingsPage(AppHost h) : base(h) { }
        public override string Key => "settings";
        public override string Title => "Configurações e segurança";
        public override string Icon => Icons.Sliders;

        readonly ContentControl _body = new ContentControl();
        AppSettings S => Host.Settings;

        protected override FrameworkElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            root.Children.Add(Header("Configurações e segurança", "Tudo fica em " + AppPaths.Root + ". Segredos são protegidos pela DPAPI do Windows."));
            root.Children.Add(_body);
            return Ui.Scroll(root);
        }

        public override void OnShow() => Render();

        TextBox Num(double v) => Ui.Input(v.ToString(CultureInfo.InvariantCulture), 90);
        static double Parse(TextBox t, double def, double min, double max)
        {
            double v;
            return double.TryParse(t.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? Math.Max(min, Math.Min(max, v)) : def;
        }
        static FrameworkElement Field(string label, FrameworkElement input, string hint = null) =>
            Ui.Row((Ui.V(Ui.T(label, 13), hint != null ? Ui.Faint(hint, 11, true) : null), Ui.Star()), (input.VCenter(), Ui.Auto)).M(0, 5, 0, 5);

        void Render()
        {
            var s = new StackPanel();

            // Inicialização
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Inicialização"),
                Ui.Switch("Iniciar com o Windows (na bandeja)", Autostart.IsEnabled(), v => Host.SetAutostart(v)).M(0, 10, 0, 0),
                Ui.Faint("Cria ou remove um atalho na pasta Inicializar do seu usuário. O registro do Windows não é alterado.", 11.5, true).M(48, 2, 0, 0),
                Ui.Faint(Host.HotKey.Registered ? "Atalho global Alt+Shift+M ativo." : "O atalho Alt+Shift+M está em uso por outro programa; use o ícone da bandeja.", 11.5).M(0, 8, 0, 0))));

            // Notificações
            var mem = Num(S.MemoryAlertPct); var memS = Num(S.MemoryAlertSeconds); var dpct = Num(S.DiskFreeAlertPct); var dgb = Num(S.DiskFreeAlertGb);
            var growth = Num(S.GrowthAlertGbPerHour); var pcpu = Num(S.ProcessCpuAlertPct); var pcpuS = Num(S.ProcessCpuAlertSeconds); var cool = Num(S.AlertCooldownMinutes); var emer = Num(S.EmergencyFreeGb);
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Notificações"),
                Ui.Switch("Notificações do Windows ativadas", S.NotificationsEnabled, v => { S.NotificationsEnabled = v; S.Save(); }).M(0, 10, 0, 6),
                Field("Memória acima de (%)", mem), Field("…por mais de (segundos)", memS),
                Field("Espaço livre abaixo de (%)", dpct), Field("…ou abaixo de (GB)", dgb),
                Field("Crescimento anormal (GB por hora)", growth), Field("Programa usando processador acima de (%)", pcpu), Field("…por mais de (segundos)", pcpuS),
                Field("Intervalo mínimo entre alertas do mesmo tipo (minutos)", cool, "Mínimo de 10 minutos."),
                Field("Modo de emergência abaixo de (GB livres)", emer, "Com espaço crítico: registros mínimos, sem transferências e sem cópias desnecessárias."),
                Ui.Faint("Nenhuma notificação dispara limpeza ou qualquer outra ação.", 11.5).M(0, 4, 0, 8),
                Ui.Primary("Salvar notificações", () =>
                {
                    S.MemoryAlertPct = Parse(mem, 90, 50, 99); S.MemoryAlertSeconds = (int)Parse(memS, 30, 5, 3600);
                    S.DiskFreeAlertPct = Parse(dpct, 10, 1, 50); S.DiskFreeAlertGb = Parse(dgb, 20, 1, 1000);
                    S.GrowthAlertGbPerHour = Parse(growth, 5, 0.1, 1000); S.ProcessCpuAlertPct = Parse(pcpu, 90, 20, 100); S.ProcessCpuAlertSeconds = (int)Parse(pcpuS, 120, 60, 3600);
                    S.AlertCooldownMinutes = (int)Parse(cool, 10, 10, 1440); S.EmergencyFreeGb = Parse(emer, 5, 1, 100);
                    S.Save(); Render();
                }, Icons.Check))));

            // Histórico e análise
            var ret = Num(S.HistoryRetentionDays); var maxMb = Num(S.HistoryMaxMb); var snap = Num(S.SnapshotIntervalHours); var workers = Num(S.ScanWorkers);
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Histórico e análise"),
                Ui.Switch("Rastrear alterações de arquivos para o histórico de crescimento", S.TrackFileChanges, v => { S.TrackFileChanges = v; S.Save(); }).M(0, 10, 0, 0),
                Ui.Faint("Vale a partir da próxima abertura do aplicativo. Só caminhos e tamanhos são registrados.", 11.5).M(48, 2, 0, 6),
                Ui.Switch("Modo econômico nas análises (prioridade baixa de disco e processador)", S.ScanBackgroundMode, v => { S.ScanBackgroundMode = v; S.Save(); }).M(0, 4, 0, 6),
                Field("Retenção do histórico (dias)", ret), Field("Tamanho máximo dos registros (MB)", maxMb),
                Field("Análise automática a cada (horas; 0 desliga)", snap, "Roda em segundo plano, com o computador ocioso."),
                Field("Threads de leitura na análise", workers),
                Ui.Primary("Salvar", () => { S.HistoryRetentionDays = (int)Parse(ret, 90, 7, 3650); S.HistoryMaxMb = (int)Parse(maxMb, 50, 5, 2000); S.SnapshotIntervalHours = (int)Parse(snap, 24, 0, 720); S.ScanWorkers = (int)Parse(workers, 3, 1, 8); S.Save(); Render(); }, Icons.Check).M(0, 6, 0, 0))));

            // Proteção
            var prot = new StackPanel();
            foreach (var p in S.ProtectedPaths.ToList())
            {
                var path = p;
                prot.Children.Add(Ui.Row((Ui.T(p, 12.5, Theme.Text, null, true), Ui.Star()), (Ui.Ghost("Remover", () => { S.ProtectedPaths.Remove(path); S.Save(); Render(); }, Icons.Close), Ui.Auto)));
            }
            if (S.ProtectedPaths.Count == 0) prot.Children.Add(Ui.Faint("Nenhum item adicionado por você (as proteções obrigatórias continuam valendo)."));
            var exts = Ui.Input(string.Join(" ", S.ProtectedExtensions), 380); var drives = Ui.Input(string.Join(" ", S.ProtectedDrives), 380);
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Lista permanente de proteção"),
                Ui.Faint("Itens aqui nunca entram em limpeza nem em migração, além das proteções obrigatórias (documentos, mídia, código, bancos de dados, chaves, backups, Git, saves, históricos de IA, Windows e programas).", 11.5, true).M(0, 2, 0, 8),
                prot,
                Ui.H(Ui.Btn("Adicionar pasta", () => { var p = Dialogs.PickFolder("Pasta que deve ficar sempre protegida"); if (p != null && !S.ProtectedPaths.Contains(p)) { S.ProtectedPaths.Add(p); S.Save(); Render(); } }, Icons.Folder),
                    Ui.Btn("Adicionar arquivo", () =>
                    {
                        var d = new Microsoft.Win32.OpenFileDialog { Title = "Arquivo que deve ficar sempre protegido", CheckFileExists = true };
                        if (d.ShowDialog() == true && !S.ProtectedPaths.Contains(d.FileName)) { S.ProtectedPaths.Add(d.FileName); S.Save(); Render(); }
                    }, Icons.FileI).M(8, 0, 0, 0)).M(0, 8, 0, 8),
                Field("Extensões protegidas (ex.: .psd .blend)", exts), Field("Unidades protegidas (ex.: D: E:)", drives),
                Ui.Primary("Salvar extensões e unidades", () =>
                {
                    S.ProtectedExtensions = exts.Text.Split(new[] { ' ', ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.StartsWith(".") ? x.ToLowerInvariant() : "." + x.ToLowerInvariant()).Distinct().ToList();
                    S.ProtectedDrives = drives.Text.Split(new[] { ' ', ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Substring(0, 1).ToUpperInvariant() + ":").Distinct().ToList();
                    S.Save(); Render();
                }, Icons.Lock))));

            // Assistente de IA
            var key = new PasswordBox { Width = 380 };
            var models = new WrapPanel();
            foreach (var m in new[] { ("claude-opus-5-5", "Claude Opus 5.5 (mais capaz)"), ("claude-sonnet-5-5", "Claude Sonnet 5.5 (equilíbrio)"), ("claude-haiku-5-5", "Claude Haiku 5.5 (mais rápido)") })
            {
                var id = m.Item1;
                models.Children.Add(Ui.Pill(m.Item2, "aimodel", S.AiModel == id, () => { S.AiModel = id; S.Save(); }));
            }
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Assistente de IA (API do Claude)"),
                Ui.Faint("Opcional. Todo o monitoramento e o diagnóstico funcionam sem ele. O assistente recebe só um resumo em texto, mostrado antes em \"Ver dados enviados\", e devolve só texto: não executa nada.", 11.5, true).M(0, 2, 0, 8),
                Ui.Switch("Assistente ativado", S.AiEnabled, v => { S.AiEnabled = v; S.Save(); }).M(0, 4, 0, 8),
                Field("Chave da API (" + (Host.Services.Assistant.HasKey ? "configurada" : "não configurada") + ")", key),
                Ui.H(Ui.Primary("Salvar chave", () => { if (key.Password.Length > 0) Host.Services.Assistant.SetKey(key.Password); key.Clear(); Render(); }, Icons.Lock), Ui.Btn("Remover chave", () => { Host.Services.Assistant.SetKey(null); Render(); }, Icons.Close).M(8, 0, 0, 0)).M(0, 4, 0, 10),
                Ui.Faint("Modelo:"), models,
                Ui.Switch("Permitir enviar caminhos completos e nomes de arquivos pessoais", S.AiAllowFullPaths, v => { S.AiAllowFullPaths = v; S.Save(); }).M(0, 8, 0, 0),
                Ui.Faint("Desligado (recomendado): caminhos pessoais vão anonimizados (%USERPROFILE%, <pasta pessoal>, só a extensão do arquivo). Documentos, conteúdos, códigos-fonte e credenciais nunca são enviados.", 11.5, true).M(48, 2, 0, 0))));

            // Google Drive API
            var cid = Ui.Input(S.DriveClientId, 380); var csec = new PasswordBox { Width = 380 };
            var api = Host.Services.DriveApi;
            var status = Ui.Faint(api.Configured ? "Conectada (escopo somente leitura de metadados)." : "Não conectada.", 11.5);
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("API do Google Drive (opcional)"),
                Ui.Faint("Necessária só para mostrar a cota da conta e para comprovar, por soma de verificação, que um arquivo migrado chegou íntegro à nuvem. Usa o escopo drive.metadata.readonly, que o Google classifica como restrito: lê metadados (nomes, tamanhos e somas), sem acesso ao conteúdo. Você precisa criar um ID de cliente OAuth do tipo \"App para computador\" no Google Cloud Console e se adicionar como usuário de teste.", 11.5, true).M(0, 2, 0, 8),
                Field("ID do cliente", cid), Field("Chave secreta do cliente", csec), status.M(0, 4, 0, 6),
                Ui.H(Ui.Primary("Conectar no navegador", async () =>
                {
                    try
                    {
                        status.Text = "Aguardando a autorização no navegador…";
                        var secret = csec.Password.Length > 0 ? csec.Password : SecretStore.Get("google.secret");
                        if (string.IsNullOrWhiteSpace(cid.Text) || string.IsNullOrEmpty(secret)) { status.Text = "Informe o ID e a chave secreta do cliente."; return; }
                        using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5))) await api.ConnectAsync(cid.Text.Trim(), secret, cts.Token);
                        status.Text = "Conectada.";
                    }
                    catch (Exception ex) { status.Text = "Não conectada: " + ex.Message; }
                }, Icons.Link), Ui.Btn("Desconectar", () => { api.Disconnect(); Render(); }, Icons.Close).M(8, 0, 0, 0)))));

            // Segurança e dados
            var rec = SafetyGate.LastRecord();
            s.Children.Add(Ui.Card(Ui.V(Ui.H2("Segurança e dados do aplicativo"),
                Ui.KeyValue("Autoteste de segurança", SafetyGate.IsOpen ? "aprovado nesta versão" : rec == null ? "ainda não executado" : "não aprovado para esta versão"),
                Ui.KeyValue("Compilação", SafetyGate.BuildId),
                Ui.KeyValue("Pasta de dados", AppPaths.Root),
                Ui.KeyValue("Auditoria", AppPaths.AuditDir),
                Ui.H(Ui.Btn("Abrir pasta de dados", () => Ui.RevealInExplorer(AppPaths.Root), Icons.Folder), Ui.Btn("Ir para a Limpeza segura", () => Host.Main?.Navigate("cleanup"), Icons.Shield).M(8, 0, 0, 0),
                    Ui.Btn("Documentação", () => Ui.RevealInExplorer(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(SettingsPage).Assembly.Location), "docs")), Icons.Info).M(8, 0, 0, 0)).M(0, 10, 0, 0),
                Ui.Faint("O Sinais do PC nunca fecha programas, desinstala aplicativos, modifica o registro do Windows ou desabilita serviços por conta própria.", 11.5, true).M(0, 10, 0, 0))));
            _body.Content = s;
        }
    }
}
