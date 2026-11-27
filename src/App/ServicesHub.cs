using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SinaisDoPC.Core;
using SinaisDoPC.Core.AiTools;
using SinaisDoPC.Core.Alerts;
using SinaisDoPC.Core.Assistant;
using SinaisDoPC.Core.Cloud;
using SinaisDoPC.Core.Duplicates;
using SinaisDoPC.Core.History;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Safety;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    /// <summary>Liga os serviços do núcleo entre si e à interface.</summary>
    public sealed class ServicesHub
    {
        readonly AppHost _h;
        public HistoryService History { get; private set; }
        public AlertEngine Alerts { get; private set; }
        public AuditLog Audit { get; private set; }
        public DriveApi DriveApi { get; private set; }
        public ClaudeAssistant Assistant { get; private set; }
        public List<AiTool> AiTools;
        public DateTime AiToolsTime;
        public DupResult Duplicates;
        public CleanupPlan LastPlan;
        public DriveStatus Drive;
        Timer _autoSnapshot;
        public event Action Changed;

        public ServicesHub(AppHost h) { _h = h; }

        public void Start()
        {
            var s = _h.Settings;
            CloudVolumes.IsGoogleDriveMount = _ => false;
            History = new HistoryService(s);
            Alerts = new AlertEngine(s);
            Audit = new AuditLog();
            DriveApi = new DriveApi(s);
            Assistant = new ClaudeAssistant(s);
            _h.Storage.ExtraRules = ExtraRules;
            _h.Storage.ScanCompleted += session =>
            {
                try { History.SaveSnapshot(session); } catch (Exception ex) { AppLog.Error("instantaneo", ex); }
                Notify();
            };
            Alerts.Raised += a => { Application.Current.Dispatcher.BeginInvoke(new Action(() => _h.Tray.Notify(a.Title, a.Text, a.Warning))); Notify(); };
            _h.Monitor.Sampled += Alerts.OnSample;
            History.IntervalRecorded += Alerts.OnInterval;
            History.ProcessesSampled += p => Alerts.OnProcesses(p, _h.Monitor.Last?.MemTotal ?? 0);
            History.Start();

            Task.Run(() =>
            {
                try
                {
                    Drive = GoogleDrive.Detect(false);
                    if (Drive.Installed && !Drive.Running)
                        Alerts.Raise(new Alert { Type = "drive", Title = "Google Drive parado", Text = "O Google Drive para computador está instalado, mas não está em execução. Nada está sendo sincronizado.", Warning = true });
                    foreach (var note in Audit.RecoverInterrupted())
                        Alerts.Raise(new Alert { Type = "limpeza-interrompida", Key = note.GetHashCode().ToString(), Title = "Operação interrompida encontrada", Text = note.Length > 200 ? note.Substring(0, 200) + "…" : note, Warning = true });
                    Notify();
                }
                catch (Exception ex) { AppLog.Error("inicio", ex); }
            });

            // Instantâneo automático diário (varredura em segundo plano, com o PC ocioso e fora do modo de emergência).
            _autoSnapshot = new Timer(_ => AutoSnapshot(), null, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30));
        }

        int _autoBusy;
        void AutoSnapshot()
        {
            try
            {
                var s = _h.Settings;
                if (s.SnapshotIntervalHours <= 0 || History.EmergencyMode) return;
                if ((_h.Monitor.Last?.Cpu ?? 100) > 30) return;
                if (Interlocked.Exchange(ref _autoBusy, 1) == 1) return;
                try
                {
                    foreach (var v in VolumeInfo.LocalVolumes().Where(v => v.Kind == "Fixo" && !v.IsCloudVirtual))
                    {
                        var last = History.Snapshots().FirstOrDefault(x => x.Volume.Equals(v.Letter, StringComparison.OrdinalIgnoreCase));
                        if (last != null && DateTime.Now - last.Time < TimeSpan.FromHours(s.SnapshotIntervalHours)) continue;
                        AppLog.Info("instantaneo", "Varredura automática de " + v.Root);
                        _h.Storage.ScanAsync(v.Root, null, CancellationToken.None, true).Wait();
                    }
                }
                finally { Volatile.Write(ref _autoBusy, 0); }
            }
            catch (Exception ex) { AppLog.Error("instantaneo", ex); }
        }

        public void Notify() => Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));

        /// <summary>Regras dinâmicas para o classificador: pastas de IA em locais personalizados e Google Drive.</summary>
        IEnumerable<KnownLocation> ExtraRules()
        {
            var list = new List<KnownLocation>();
            void Add(string id, string path, Category c, Risk r, string label, string purpose, string action)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                try { if (!Directory.Exists(path)) return; } catch { return; }
                list.Add(new KnownLocation { Id = id, Pattern = PathUtil.Normalize(path), Category = c, Risk = r, Label = label, Purpose = purpose, Action = action, Evidence = "Local lido de variável de ambiente ou configuração do programa neste PC." });
            }
            foreach (var v in new[] { "HF_HOME", "HF_HUB_CACHE" })
                Add("ai.env." + v, Environment.GetEnvironmentVariable(v), Category.InteligenciaArtificial, Risk.Amarelo, "Cache do Hugging Face (" + v + ")", "Modelos e conjuntos de dados baixados por bibliotecas Python.", "Comandos oficiais: hf cache ls e hf cache rm.");
            Add("ai.env.torch", Environment.GetEnvironmentVariable("TORCH_HOME"), Category.InteligenciaArtificial, Risk.Amarelo, "Cache do PyTorch (TORCH_HOME)", "Modelos baixados pelo PyTorch.", KnowledgeBase.ActReview);
            Add("ai.env.ollama", Environment.GetEnvironmentVariable("OLLAMA_MODELS"), Category.InteligenciaArtificial, Risk.Laranja, "Modelos do Ollama (OLLAMA_MODELS)", "Modelos baixados pelo Ollama.", "ollama rm <modelo>");
            if (AiTools != null)
                foreach (var t in AiTools)
                    foreach (var l in t.Locations.Where(x => x.Kind == AiKind.Modelos && x.Path != null))
                        Add("ai.tool." + t.Id + ":" + l.Path, l.Path, Category.InteligenciaArtificial, Risk.Laranja, t.Name + ": " + l.Label, l.Note ?? "Modelos de IA.", l.OfficialCleanup ?? KnowledgeBase.ActReview);
            return list;
        }

        public CleanupEngine NewCleanupEngine()
        {
            var s = _h.Settings;
            var policy = new ProtectionPolicy(s.ProtectedPaths, s.ProtectedExtensions, s.ProtectedDrives);
            return new CleanupEngine(policy, CleanupRules.BuiltIn());
        }

        public void Stop()
        {
            _autoSnapshot?.Dispose();
            History?.Dispose();
        }

        // ---------------- Contexto para o assistente ----------------

        public string BuildAssistantContext()
        {
            var cb = new ContextBuilder(_h.Settings.AiAllowFullPaths);
            var snap = _h.Monitor.Last;
            cb.Section("Computador agora");
            if (snap != null)
            {
                cb.Line("Processador: " + (snap.Cpu.HasValue ? Fmt.Pct(snap.Cpu.Value) : "indisponível") + "; memória: " + Fmt.Pct(snap.MemPct) + " (" + Fmt.Gb(snap.MemUsed) + " de " + Fmt.Gb(snap.MemTotal) + " GB); ligado há " + Fmt.Duration(snap.Uptime) + ".");
                foreach (var d in snap.Disks) cb.Line("Unidade " + d.Letter + (d.IsCloudVirtual ? " (virtual do Google Drive; espaço informado é o do disco local)" : "") + ": " + Fmt.Bytes(d.Total) + " no total, " + Fmt.Bytes(d.Free) + " livres.");
            }
            foreach (var sess in _h.Storage.All())
            {
                var r = sess.Result; var rec = sess.Reconciliation;
                cb.Section("Análise de armazenamento de " + r.RootPath + " em " + Fmt.Date(r.Finished));
                if (r.IsVolumeRoot)
                {
                    cb.Line("Ocupado segundo o Windows: " + Fmt.Bytes(rec.VolumeUsed) + ". Identificado pela varredura: " + Fmt.Bytes(rec.Identified) + ". Não identificado: " + Fmt.Bytes(rec.Unidentified) + " (componentes possíveis, não medidos: " + string.Join(" ", rec.PossibleComponents) + ")");
                    cb.Line("Pastas sem permissão de leitura: " + rec.InaccessibleDirs + ". Hard links descontados: " + Fmt.Bytes(rec.HardLinkBytes) + ".");
                }
                cb.Line("Por categoria (espaço em disco):");
                foreach (var kv in r.ByCategory().OrderByDescending(k => k.Value.Alloc).Take(14)) cb.Line("- " + Names.Of(kv.Key) + ": " + Fmt.Bytes(kv.Value.Alloc) + " em " + Fmt.Num(kv.Value.Count) + " arquivos");
                cb.Line("Maiores grupos identificados (regra, risco, ação recomendada):");
                foreach (var rs in r.RuleStats.Where(x => x.Rule != null).Take(18))
                    cb.Line("- " + rs.Rule.Label + " [" + Names.Short(rs.Rule.Risk) + "; " + Names.Of(rs.Rule.Category) + "]: " + Fmt.Bytes(rs.Alloc) + ". Ação: " + rs.Rule.Action + (rs.Rule.Evidence == KnowledgeBase.EvInferred ? " (finalidade inferida)" : ""));
                var unknown = r.RuleStats.FirstOrDefault(x => x.Rule == null);
                if (unknown != null) cb.Line("- Não identificado pela base de conhecimento: " + Fmt.Bytes(unknown.Alloc));
                cb.Line("Maiores pastas de primeiro e segundo nível:");
                foreach (var c in r.Root.Children.Take(8))
                {
                    cb.Line("- " + cb.P(c.FullPath, c.Class) + ": " + Fmt.Bytes(c.Alloc));
                    foreach (var g in c.Children.Take(3)) cb.Line("  - " + cb.P(g.FullPath, g.Class) + ": " + Fmt.Bytes(g.Alloc));
                }
                cb.Line("Maiores arquivos:");
                foreach (var f in r.BigFiles.Take(12)) cb.Line("- " + cb.P(f.FullPath, f.Class) + ": " + Fmt.Bytes(f.Alloc) + ", modificado em " + Fmt.DateShort(f.ModifiedDate) + (f.Class?.Rule != null ? " (" + f.Class.Rule.Label + ")" : ""));
            }
            if (AiTools != null && AiTools.Count > 0)
            {
                cb.Section("Ferramentas de IA e desenvolvimento (" + Fmt.Date(AiToolsTime) + ")");
                foreach (var t in AiTools.Take(12))
                {
                    var kinds = t.Locations.GroupBy(l => l.Kind).OrderByDescending(g => g.Sum(x => x.Alloc)).Take(4).Select(g => AiKindInfo.Name(g.Key) + " " + Fmt.Bytes(g.Sum(x => x.Alloc)));
                    cb.Line("- " + t.Name + ": " + Fmt.Bytes(t.Total) + " (" + string.Join("; ", kinds) + ")" + (t.Running ? ", em execução" : ""));
                }
            }
            try
            {
                bool partial; int n;
                var g24 = History.Growth(TimeSpan.FromHours(24), out partial, out n);
                var free = History.FreeSamples(TimeSpan.FromDays(7));
                cb.Section("Histórico");
                if (free.Count >= 2)
                    foreach (var vol in free.Last().Free.Keys)
                    {
                        long first = free.First().Free.TryGetValue(vol, out var a) ? a : 0, last = free.Last().Free[vol];
                        cb.Line("Espaço livre em " + vol + " desde " + Fmt.Date(free.First().Time) + ": " + Fmt.Bytes(first) + " → " + Fmt.Bytes(last) + " (variação " + Fmt.Bytes(last - first) + ").");
                    }
                else cb.Line("Ainda não há amostras suficientes de espaço livre (o registro começa quando o aplicativo é instalado).");
                cb.Line("Crescimento por pasta nas últimas 24 h (alterações observadas" + (partial ? "; parte dos eventos foi perdida" : "") + "):");
                foreach (var b in g24.Where(x => x.Delta > 0).Take(10)) cb.Line("- " + cb.P(b.Path) + ": +" + Fmt.Bytes(b.Delta) + " (" + b.Created + " criados, " + b.Changed + " alterados)");
                foreach (var b in g24.Where(x => x.Delta < 0).OrderBy(x => x.Delta).Take(5)) cb.Line("- " + cb.P(b.Path) + ": " + Fmt.Bytes(b.Delta));
                var w = History.Writes(TimeSpan.FromHours(24));
                if (w.Count > 0)
                {
                    cb.Line("Atividade de gravação por processo nas últimas 24 h (gravar não é o mesmo que ocupar espaço):");
                    foreach (var kv in w.OrderByDescending(x => x.Value).Take(8)) cb.Line("- " + kv.Key + ": " + Fmt.Bytes(kv.Value) + " gravados");
                }
            }
            catch (Exception ex) { cb.Line("Histórico indisponível: " + ex.Message); }
            if (LastPlan != null)
            {
                cb.Section("Última simulação da Limpeza segura (" + Fmt.Date(LastPlan.Created) + ")");
                foreach (var rp in LastPlan.Rules) cb.Line("- " + rp.Rule.Name + ": " + rp.Items.Count + " itens elegíveis, " + Fmt.Bytes(rp.Bytes) + "; " + rp.Skipped.Count + " ignorados por segurança" + (rp.BlockedRoots.Count > 0 ? "; bloqueados: " + string.Join("; ", rp.BlockedRoots.Select(b => b.Value).Distinct().Take(3)) : ""));
            }
            if (Duplicates != null)
            {
                cb.Section("Duplicados confirmados por SHA-256");
                cb.Line(Duplicates.Groups.Count + " grupos, " + Fmt.Bytes(Duplicates.Wasted) + " em cópias extras (nada é apagado automaticamente).");
            }
            if (Drive != null)
            {
                cb.Section("Google Drive para computador");
                cb.Line("Instalado: " + (Drive.Installed ? "sim" : "não") + "; em execução: " + (Drive.Running ? "sim" : "não") + "; modo streaming: " + (Drive.StreamingMode ? "sim (" + Drive.MountRoot + ")" : "não detectado") + (Drive.CacheBytes.HasValue ? "; cache local: " + Fmt.Bytes(Drive.CacheBytes.Value) : "") + ".");
            }
            cb.Section("Ações disponíveis no aplicativo");
            cb.Line("Limpeza segura (regras verdes: temporários com mais de 7 dias, cache de sombreadores DirectX, cache de miniaturas, caches Chromium/Electron com o aplicativo fechado), sempre com simulação e autorização. Migração para o Google Drive com conferência por SHA-256. Ferramentas oficiais do Windows (Sensor de Armazenamento, Limpeza de Disco).");
            return cb.ToString();
        }
    }
}
