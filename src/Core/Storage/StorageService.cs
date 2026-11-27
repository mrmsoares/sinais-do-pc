using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SinaisDoPC.Core.Settings;

namespace SinaisDoPC.Core.Storage
{
    /// <summary>Conciliação entre o que a varredura identificou e o que o sistema de arquivos informa.</summary>
    public sealed class Reconciliation
    {
        public long VolumeUsed;          // total − livre, segundo o Windows
        public long Identified;          // soma do espaço alocado de tudo que foi lido
        public long? Mft;                // tabela de arquivos do NTFS, se o Windows informou
        public long Unidentified;        // VolumeUsed − Identified − Mft (pode ser negativo por arredondamentos)
        public int InaccessibleDirs;
        public List<string> InaccessibleSample = new List<string>();
        public long HardLinkBytes;
        public long CompressedSavings;
        public long CloudLogical, CloudLocal;
        public List<string> PossibleComponents = new List<string>();
        public List<string> Notes = new List<string>();

        public static Reconciliation From(ScanResult r)
        {
            var rec = new Reconciliation();
            if (r.Volume == null || !r.IsVolumeRoot) return rec;
            rec.VolumeUsed = (long)(r.Volume.Total - r.Volume.Free);
            rec.Identified = r.Root.Alloc;
            rec.Mft = r.MftBytes;
            rec.Unidentified = rec.VolumeUsed - rec.Identified - (rec.Mft ?? 0);
            rec.InaccessibleDirs = r.Inaccessible.Count;
            rec.InaccessibleSample = r.Inaccessible.Take(30).Select(d => d.FullPath).ToList();
            rec.HardLinkBytes = r.HardLinkDuplicateBytes;
            rec.CompressedSavings = r.CompressedSavings;
            rec.CloudLogical = r.CloudLogical;
            rec.CloudLocal = r.CloudLocalAlloc;

            // Componentes que o Windows não deixa medir sem privilégios. Listados como possibilidades,
            // nunca como explicação comprovada.
            if (r.Inaccessible.Any(d => d.FullPath.EndsWith("System Volume Information", StringComparison.OrdinalIgnoreCase)))
                rec.PossibleComponents.Add("Conteúdo de System Volume Information (pontos de restauração e cópias de sombra, quando a Proteção do Sistema está ativa).");
            if (rec.Mft == null)
                rec.PossibleComponents.Add("Metadados do NTFS (tabela de arquivos MFT, diário de alterações e registro de transações).");
            rec.PossibleComponents.Add("Armazenamento reservado do Windows para atualizações (quando ativado).");
            if (rec.InaccessibleDirs > 0)
                rec.PossibleComponents.Add(rec.InaccessibleDirs + " pasta(s) sem permissão de leitura para a sua conta.");
            rec.PossibleComponents.Add("Arquivos criados ou ampliados durante a própria varredura.");

            rec.Notes.Add("Hard links: " + Fmt.Bytes(rec.HardLinkBytes) + " em nomes adicionais de arquivos já contados (descontados para não somar duas vezes).");
            if (rec.CompressedSavings > 0) rec.Notes.Add("Arquivos compactados, esparsos ou com compactação do Windows ocupam " + Fmt.Bytes(rec.CompressedSavings) + " a menos que o tamanho lógico.");
            if (rec.CloudLogical > 0) rec.Notes.Add("Arquivos de serviços de nuvem: " + Fmt.Bytes(rec.CloudLogical) + " de tamanho lógico, dos quais " + Fmt.Bytes(rec.CloudLocal) + " estão no disco. Nada foi baixado durante a análise.");
            if (r.Links.Count > 0) rec.Notes.Add(r.Links.Count.ToString("N0", Fmt.PtBr) + " links (junctions, links simbólicos, aliases) não foram seguidos para não contar o mesmo conteúdo duas vezes.");
            if (rec.Unidentified < 0) rec.Notes.Add("O identificado ficou maior que o ocupado informado pelo Windows. Isso acontece quando arquivos encolhem ou são apagados durante a varredura, ou quando entradas de diretório estão desatualizadas. A diferença não foi atribuída a nada.");
            return rec;
        }
    }

    public sealed class ScanSession
    {
        public ScanResult Result;
        public Classifier Classifier;
        public Reconciliation Reconciliation;
    }

    /// <summary>Executa e guarda varreduras. Somente leitura.</summary>
    public sealed class StorageService
    {
        readonly AppSettings _settings;
        readonly object _lock = new object();
        readonly Dictionary<string, ScanSession> _sessions = new Dictionary<string, ScanSession>(StringComparer.OrdinalIgnoreCase);
        public event Action<ScanSession> ScanCompleted;
        public Func<IEnumerable<KnownLocation>> ExtraRules; // Google Drive, ferramentas de IA etc.
        public Func<string, bool> SkipDirectory;

        public StorageService(AppSettings settings) { _settings = settings; }

        public ScanSession Get(string root)
        {
            lock (_lock) { ScanSession s; return _sessions.TryGetValue(PathUtil.Normalize(root), out s) ? s : null; }
        }

        public IEnumerable<ScanSession> All() { lock (_lock) return _sessions.Values.ToList(); }

        public List<KnownLocation> CurrentRules()
        {
            var rules = KnowledgeBase.UserProtected(_settings.ProtectedPaths);
            rules.AddRange(KnowledgeBase.BuiltIn());
            rules.AddRange(KnowledgeBase.SteamLibraries());
            if (ExtraRules != null)
            {
                try { rules.AddRange(ExtraRules()); } catch (Exception ex) { AppLog.Error("regras", ex); }
            }
            return rules;
        }

        public Classifier NewClassifier(string root) => new Classifier(CurrentRules(), Path.GetPathRoot(PathUtil.Normalize(root)));

        public Task<ScanSession> ScanAsync(string root, IProgress<ScanProgress> progress, CancellationToken ct, bool? background = null)
        {
            return Task.Run(() =>
            {
                var classifier = NewClassifier(root);
                var opt = new ScanOptions
                {
                    Workers = Math.Max(1, _settings.ScanWorkers),
                    Background = background ?? _settings.ScanBackgroundMode,
                    Classifier = classifier,
                    SkipDirectory = SkipDirectory,
                };
                var r = new VolumeScanner(opt).Scan(root, progress, ct);
                var s = new ScanSession { Result = r, Classifier = classifier, Reconciliation = Reconciliation.From(r) };
                if (!r.Cancelled)
                {
                    lock (_lock) _sessions[PathUtil.Normalize(r.RootPath)] = s;
                    AppLog.Info("varredura", string.Format("{0}: {1:N0} pastas, {2:N0} arquivos, {3} em {4}", r.RootPath, r.TotalDirs, r.TotalFiles, Fmt.Bytes(r.Root.Alloc), Fmt.Duration(r.Duration)));
                    try { ScanCompleted?.Invoke(s); } catch (Exception ex) { AppLog.Error("varredura", ex); }
                }
                return s;
            }, ct);
        }
    }
}
