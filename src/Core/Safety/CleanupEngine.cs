using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Safety
{
    public enum CleanupMethod { PermanentDelete, Quarantine, RecycleBin }

    public sealed class PlanItem
    {
        public FileIdentity Id;
        public string RuleId;
        public string Root;
        public bool Selected = true;
        public string Path => Id.Path;
    }

    public sealed class SkippedItem
    {
        public string Path, RuleId, Reason;
        public long Size;
    }

    public sealed class RulePlan
    {
        public CleanupRule Rule;
        public List<string> Roots = new List<string>();
        public List<KeyValuePair<string, string>> BlockedRoots = new List<KeyValuePair<string, string>>();
        public List<PlanItem> Items = new List<PlanItem>();
        public List<SkippedItem> Skipped = new List<SkippedItem>();
        public long Bytes => Items.Sum(i => i.Id.AllocSize);
        public long SelectedBytes => Items.Where(i => i.Selected).Sum(i => i.Id.AllocSize);
        public Dictionary<string, int> SkipReasons()
        {
            var d = new Dictionary<string, int>();
            foreach (var s in Skipped) { int n; d.TryGetValue(s.Reason, out n); d[s.Reason] = n + 1; }
            return d;
        }
    }

    public sealed class CleanupPlan
    {
        public DateTime Created = DateTime.Now;
        public List<RulePlan> Rules = new List<RulePlan>();
        public long TotalBytes => Rules.Sum(r => r.Bytes);
        public int TotalItems => Rules.Sum(r => r.Items.Count);
        public long SelectedBytes => Rules.Sum(r => r.SelectedBytes);
        public int SelectedItems => Rules.Sum(r => r.Items.Count(i => i.Selected));
    }

    public sealed class ItemResult
    {
        public string Path, RuleId;
        public long Size;
        public OpResult Result;
    }

    public sealed class CleanupReport
    {
        public string OperationId;
        public DateTime Started, Finished;
        public CleanupMethod Method;
        public List<ItemResult> Items = new List<ItemResult>();
        public long FreedBytes => Items.Where(i => i.Result.Outcome == OpOutcome.Done).Sum(i => i.Result.FreedBytes);
        public int Done => Items.Count(i => i.Result.Outcome == OpOutcome.Done);
        public int Skipped => Items.Count(i => i.Result.Outcome == OpOutcome.Skipped);
        public int Failed => Items.Count(i => i.Result.Outcome == OpOutcome.Failed);
        public Dictionary<string, long> VolumeFreeBefore = new Dictionary<string, long>(), VolumeFreeAfter = new Dictionary<string, long>();
        public bool Cancelled;
        public string QuarantineDir;
    }

    /// <summary>
    /// Fluxo obrigatório: (1) analisar sem modificar; (2) identificar só itens elegíveis pelas regras;
    /// (3) simular; (4) mostrar caminhos, motivos, riscos e espaço; (5) autorização explícita (interface);
    /// (6) revalidar cada item imediatamente antes; (7) executar só o autorizado e relatar o resultado real.
    /// </summary>
    public sealed class CleanupEngine
    {
        readonly ProtectionPolicy _policy;
        readonly List<CleanupRule> _rules;
        public CleanupEngine(ProtectionPolicy policy, IEnumerable<CleanupRule> rules) { _policy = policy; _rules = rules.ToList(); }
        public IReadOnlyList<CleanupRule> Rules => _rules;

        // ------------------------- 1 a 4: análise e simulação -------------------------

        public CleanupPlan Analyze(IEnumerable<string> ruleIds = null, IProgress<string> progress = null, CancellationToken ct = default)
        {
            var plan = new CleanupPlan();
            foreach (var rule in _rules)
            {
                if (ruleIds != null && !ruleIds.Contains(rule.Id)) continue;
                var rp = new RulePlan { Rule = rule };
                plan.Rules.Add(rp);
                IEnumerable<string> roots;
                try { roots = rule.Roots().ToList(); } catch (Exception ex) { rp.BlockedRoots.Add(new KeyValuePair<string, string>("(raízes)", ex.Message)); continue; }
                foreach (var r0 in roots)
                {
                    if (ct.IsCancellationRequested) return plan;
                    if (string.IsNullOrWhiteSpace(r0) || !Directory.Exists(r0)) continue;
                    if (PathUtil.IsReparse(r0)) { rp.BlockedRoots.Add(new KeyValuePair<string, string>(r0, "A raiz é um link ou junction; não é seguida")); continue; }
                    var root = PathUtil.RealPath(r0);
                    if (root == null) continue;
                    if (ProtectionPolicy.IsForbiddenRoot(root)) { rp.BlockedRoots.Add(new KeyValuePair<string, string>(root, "Pasta que nunca pode ser limpa inteira")); continue; }
                    var rootProt = _policy.Check(Path.Combine(root, "x"), root);
                    if (rootProt != null && rootProt.StartsWith("Dentro de")) { rp.BlockedRoots.Add(new KeyValuePair<string, string>(root, rootProt)); continue; }
                    string blocker = null;
                    try { blocker = rule.RootBlocker?.Invoke(root); } catch (Exception ex) { blocker = "Verificação do aplicativo falhou: " + ex.Message; }
                    if (blocker != null) { rp.BlockedRoots.Add(new KeyValuePair<string, string>(root, blocker)); continue; }
                    rp.Roots.Add(root);
                    progress?.Report(rule.Name + ": " + root);
                    Walk(rule, root, rp, ct);
                }
            }
            return plan;
        }

        void Walk(CleanupRule rule, string root, RulePlan rp, CancellationToken ct)
        {
            var st = new Stack<string>();
            st.Push(root);
            while (st.Count > 0 && !ct.IsCancellationRequested)
            {
                var dir = st.Pop();
                string[] files, dirs;
                try { files = Directory.GetFiles(dir); dirs = rule.Recursive ? Directory.GetDirectories(dir) : new string[0]; }
                catch (Exception ex) { rp.Skipped.Add(new SkippedItem { Path = dir, RuleId = rule.Id, Reason = "Pasta não pôde ser lida: " + ex.GetType().Name }); continue; }
                foreach (var d in dirs)
                {
                    if (PathUtil.IsReparse(d)) { rp.Skipped.Add(new SkippedItem { Path = d, RuleId = rule.Id, Reason = "Link ou junction: não é seguido" }); continue; }
                    if (ProtectionPolicy.ProtectedFolderNames.Contains(Path.GetFileName(d))) { rp.Skipped.Add(new SkippedItem { Path = d, RuleId = rule.Id, Reason = "Pasta protegida (" + Path.GetFileName(d) + ")" }); continue; }
                    st.Push(d);
                }
                foreach (var f in files) Consider(rule, root, f, rp);
            }
        }

        void Consider(CleanupRule rule, string root, string path, RulePlan rp)
        {
            var id = SafeFileOps.Identify(path);
            if (id == null) { rp.Skipped.Add(new SkippedItem { Path = path, RuleId = rule.Id, Reason = "Não foi possível ler os atributos" }); return; }
            string why = PreCheck(rule, root, id);
            if (why == null) why = ProbeContent(rule, path);
            if (why != null) { rp.Skipped.Add(new SkippedItem { Path = path, RuleId = rule.Id, Reason = why, Size = id.AllocSize }); return; }
            rp.Items.Add(new PlanItem { Id = id, RuleId = rule.Id, Root = root });
        }

        string PreCheck(CleanupRule rule, string root, FileIdentity id)
        {
            var a = id.Attributes;
            if ((a & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return "Link ou ponto de nova análise";
            if ((a & (Win32.FILE_ATTRIBUTE_OFFLINE | Win32.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32.FILE_ATTRIBUTE_RECALL_ON_OPEN)) != 0) return "Arquivo de nuvem (não é limpo pelo Sinais do PC)";
            if (rule.SkipHiddenSystemReadOnly && (a & (Win32.FILE_ATTRIBUTE_HIDDEN | Win32.FILE_ATTRIBUTE_SYSTEM | Win32.FILE_ATTRIBUTE_READONLY)) != 0) return "Arquivo oculto, de sistema ou somente leitura";
            if (id.Links != 1) return "Arquivo com " + id.Links + " nomes (hard links): apagar um nome não libera espaço";
            var prot = _policy.Check(id.Path, root, rule.AllowedProtectedNames);
            if (prot != null) return prot;
            if (rule.AllowedNames != null && !rule.AllowedNames.IsMatch(Path.GetFileName(id.Path))) return "Nome fora do padrão documentado da regra (finalidade não confirmada)";
            var newest = DateTime.FromFileTime(Math.Max(id.LastWrite, Math.Max(id.Created, id.LastAccess)));
            if (DateTime.Now - newest < rule.MinAge) return "Criado, modificado ou acessado há menos de " + rule.MinAge.TotalDays.ToString("N0") + " dias";
            return null;
        }

        /// <summary>Confirma que não está em uso e confere a assinatura do conteúdo (lê só 64 bytes).</summary>
        static string ProbeContent(CleanupRule rule, string path)
        {
            using (var h = Win32.CreateFile(Win32.LongPath(path), Win32.GENERIC_READ, Win32.FILE_SHARE_NONE, IntPtr.Zero, Win32.OPEN_EXISTING,
                Win32.FILE_FLAG_OPEN_REPARSE_POINT | Win32.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    return err == Win32.ERROR_SHARING_VIOLATION || err == Win32.ERROR_LOCK_VIOLATION ? "Em uso por outro programa" :
                           err == Win32.ERROR_ACCESS_DENIED ? "Sem permissão de leitura" : "Não foi possível abrir (código " + err + ")";
                }
                var head = new byte[SafeFileOps.HeadBytes];
                int n;
                try { using (var fs = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read, 4096, false)) n = fs.Read(head, 0, head.Length); }
                catch (Exception ex) { return "Não foi possível ler o início do arquivo: " + ex.GetType().Name; }
                if (rule.BlockImportantSignatures)
                {
                    var sig = FileSignatures.Detect(head, n);
                    if (sig != null) return "O conteúdo parece ser um arquivo importante (" + sig + "), apesar do nome";
                }
                if (rule.ContentCheck != null && !rule.ContentCheck(Path.GetFileName(path), head, n)) return "Conteúdo sem a " + (rule.ContentCheckDescription ?? "assinatura esperada");
            }
            return null;
        }

        // ------------------------- 6 e 7: revalidação e execução -------------------------

        public CleanupReport Execute(CleanupPlan plan, CleanupMethod method, string quarantineRoot, AuditLog audit, IProgress<int> progress = null, CancellationToken ct = default)
        {
            var report = new CleanupReport { OperationId = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6), Started = DateTime.Now, Method = method };
            var items = plan.Rules.SelectMany(r => r.Items.Where(i => i.Selected).Select(i => new { r.Rule, Item = i })).ToList();
            string qdir = null;
            if (method == CleanupMethod.Quarantine)
            {
                if (string.IsNullOrEmpty(quarantineRoot)) throw new InvalidOperationException("Escolha um volume para a quarentena.");
                qdir = Path.Combine(quarantineRoot, "SinaisDoPC-Quarentena", report.OperationId);
                Directory.CreateDirectory(qdir);
                report.QuarantineDir = qdir;
            }
            foreach (var v in items.Select(i => Path.GetPathRoot(i.Item.Path)).Distinct(StringComparer.OrdinalIgnoreCase))
                report.VolumeFreeBefore[v] = FreeBytes(v);

            audit?.Begin(report, items.Count, items.Sum(i => i.Item.Id.AllocSize), plan.Rules.Where(r => r.Items.Any(i => i.Selected)).Select(r => r.Rule.Id));
            int k = 0;
            foreach (var x in items)
            {
                if (ct.IsCancellationRequested) { report.Cancelled = true; break; }
                OpResult res;
                try
                {
                    switch (method)
                    {
                        case CleanupMethod.Quarantine:
                            res = SafeFileOps.QuarantineValidated(x.Item.Id, x.Item.Root, _policy, x.Rule, qdir, (orig, dest, sha) => audit?.Manifest(report.OperationId, qdir, orig, dest, sha, x.Item.Id.Size));
                            break;
                        case CleanupMethod.RecycleBin:
                            res = SafeFileOps.RecycleValidated(x.Item.Id, x.Item.Root, _policy, x.Rule);
                            break;
                        default:
                            res = SafeFileOps.DeleteValidated(x.Item.Id, x.Item.Root, _policy, x.Rule);
                            break;
                    }
                }
                catch (Exception ex) { res = OpResult.Fail("Erro inesperado; nada foi feito com o arquivo: " + ex.Message); }
                var ir = new ItemResult { Path = x.Item.Path, RuleId = x.Rule.Id, Size = x.Item.Id.AllocSize, Result = res };
                report.Items.Add(ir);
                audit?.Item(report.OperationId, ir, method);
                progress?.Report(++k);
            }
            foreach (var v in report.VolumeFreeBefore.Keys.ToList()) report.VolumeFreeAfter[v] = FreeBytes(v);
            report.Finished = DateTime.Now;
            audit?.End(report);
            return report;
        }

        public static long FreeBytes(string root)
        {
            ulong a, t, f;
            return Win32.GetDiskFreeSpaceEx(root, out a, out t, out f) ? (long)f : -1;
        }
    }
}
