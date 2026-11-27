using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SinaisDoPC.Core.Native;
using SinaisDoPC.Core.Safety;

namespace SinaisDoPC.Core.Cloud
{
    public enum MigState
    {
        Pendente,          // inventariado, ainda não copiado
        Bloqueado,         // não pode ser migrado (programa, banco de dados ativo, VM, projeto...)
        Conflito,          // já existe um item com o mesmo nome no destino: nada é sobrescrito
        Copiado,           // cópia local conferida por SHA-256; aguardando envio/confirmação da nuvem
        NaNuvemSemHash,    // a nuvem tem o arquivo, mas não informou soma de verificação
        Conferido,         // a nuvem informou soma idêntica
        Divergente,        // a nuvem informou soma diferente
        BackupConferido,   // além da nuvem, uma cópia de segurança independente foi conferida
        OriginalNaLixeira, // original movido para a Lixeira após nova autorização
        Falhou,
    }

    public sealed class MigItem
    {
        public string Source, Rel, Dest;
        public long Size, SourceWrite;
        public string Sha256, Md5;
        public MigState State;
        public string Note;
        public string Partial; // arquivo parcial criado pelo próprio app durante a cópia
    }

    public sealed class MigrationJob
    {
        public string Id;
        public DateTime Created;
        public string DestRoot;     // pasta de destino (dentro do Meu Drive)
        public string MyDriveRoot;  // raiz do Meu Drive, para localizar o arquivo na API
        public List<string> Sources = new List<string>();
        public string BackupRoot;
        public List<MigItem> Items = new List<MigItem>();
        public List<string> Log = new List<string>();

        public string FilePath => Path.Combine(AppPaths.MigrationDir, Id + ".json");
        public long Bytes(MigState s) => Items.Where(i => i.State == s).Sum(i => i.Size);
        public int Count(MigState s) => Items.Count(i => i.State == s);

        public void Save(string dir = null)
        {
            var d = new Dictionary<string, object>
            {
                ["id"] = Id, ["criado"] = Created, ["destino"] = DestRoot, ["meuDrive"] = MyDriveRoot, ["origens"] = Sources, ["backup"] = BackupRoot, ["log"] = Log,
                ["itens"] = Items.Select(i => (object)new Dictionary<string, object>
                {
                    ["o"] = i.Source, ["r"] = i.Rel, ["d"] = i.Dest, ["t"] = i.Size.ToString(System.Globalization.CultureInfo.InvariantCulture), ["w"] = i.SourceWrite.ToString(System.Globalization.CultureInfo.InvariantCulture), ["sha"] = i.Sha256, ["md5"] = i.Md5,
                    ["e"] = i.State.ToString(), ["n"] = i.Note, ["p"] = i.Partial,
                }).ToList(),
            };
            var file = dir == null ? FilePath : Path.Combine(dir, Id + ".json");
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(d), Encoding.UTF8);
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }

        public static MigrationJob Load(string file)
        {
            var d = Json.ParseObject(File.ReadAllText(file, Encoding.UTF8));
            var j = new MigrationJob { Id = d.Str("id"), DestRoot = d.Str("destino"), MyDriveRoot = d.Str("meuDrive"), BackupRoot = d.Str("backup") };
            DateTime c; if (DateTime.TryParse(d.Str("criado"), null, System.Globalization.DateTimeStyles.RoundtripKind, out c)) j.Created = c;
            j.Sources = d.Arr("origens")?.OfType<string>().ToList() ?? new List<string>();
            j.Log = d.Arr("log")?.OfType<string>().ToList() ?? new List<string>();
            foreach (var o in d.Arr("itens") ?? new List<object>())
            {
                var x = o as Dictionary<string, object>;
                MigState st; Enum.TryParse(x.Str("e"), out st);
                j.Items.Add(new MigItem { Source = x.Str("o"), Rel = x.Str("r"), Dest = x.Str("d"), Size = x.Long("t"), SourceWrite = x.Long("w"), Sha256 = x.Str("sha"), Md5 = x.Str("md5"), State = st, Note = x.Str("n"), Partial = x.Str("p") });
            }
            return j;
        }

        public static List<MigrationJob> All()
        {
            var list = new List<MigrationJob>();
            foreach (var f in Directory.GetFiles(AppPaths.MigrationDir, "*.json"))
                try { list.Add(Load(f)); } catch (Exception ex) { AppLog.Error("migracao", ex); }
            return list.OrderByDescending(j => j.Created).ToList();
        }
    }

    /// <summary>Onde a cópia é gravada (o Meu Drive real ou, nos testes, uma pasta com falhas simuladas).</summary>
    public interface IMigrationTarget
    {
        /// <summary>Espaço livre no volume onde os arquivos ficam até serem enviados (cache do Google Drive).</summary>
        long StagingFree();
        Stream CreateNew(string path);
        bool Exists(string path);
        Stream OpenRead(string path);
        void Rename(string from, string to);
        void RemoveOwnPartial(string path);
    }

    public interface ICloudVerifier
    {
        bool Available { get; }
        Task<CloudCheck> CheckAsync(MigrationJob job, MigItem item, CancellationToken ct);
    }

    public sealed class LocalTarget : IMigrationTarget
    {
        readonly string _stagingRoot;
        public LocalTarget(string stagingRoot) { _stagingRoot = stagingRoot; }
        public long StagingFree() => CleanupEngine.FreeBytes(Path.GetPathRoot(_stagingRoot));
        public Stream CreateNew(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)); return new FileStream(Win32.LongPath(path), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough); }
        public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
        public Stream OpenRead(string path) => new FileStream(Win32.LongPath(path), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        public void Rename(string from, string to) => File.Move(from, to); // falha se o destino existir: nada é sobrescrito
        public void RemoveOwnPartial(string path) { if (path != null && path.EndsWith(MigrationEngine.PartialSuffix) && File.Exists(path)) File.Delete(path); }
    }

    /// <summary>Confere pela API do Google Drive; sem a API, nada pode ser comprovado.</summary>
    public sealed class DriveApiVerifier : ICloudVerifier
    {
        readonly DriveApi _api;
        public DriveApiVerifier(DriveApi api) { _api = api; }
        public bool Available => _api != null && _api.Configured;
        public Task<CloudCheck> CheckAsync(MigrationJob job, MigItem item, CancellationToken ct)
        {
            var rel = item.Dest.Substring(PathUtil.Normalize(job.MyDriveRoot).Length).Trim('\\');
            return _api.CheckAsync(rel.Split('\\'), ct);
        }
    }

    /// <summary>
    /// Assistente de migração para a nuvem, em etapas que nunca removem nada sem comprovação:
    /// 1 inventário; 2 cópia em lotes (sem sobrescrever, conferida por SHA-256); 3/4 confirmação do envio e
    /// da integridade pela API do Google Drive; 5 relatório; 6 conferência de uma cópia de segurança
    /// independente; 7 só então, com nova autorização, o original vai para a Lixeira.
    /// Se qualquer comprovação falhar, o original fica intacto. O estado é gravado após cada arquivo,
    /// permitindo retomar depois de interrupções.
    /// </summary>
    public sealed class MigrationEngine
    {
        public const string PartialSuffix = ".sinaisdopc-parcial";
        public long SafetyMarginBytes = 2L << 30;
        public long BatchBytes = 2L << 30;
        public string JobDir; // null = pasta padrão
        public Func<bool> EmergencyMode = () => false;

        static readonly HashSet<string> BlockedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".db",".sqlite",".sqlite3",".db3",".mdb",".accdb",".mdf",".ldf",".ndf",".ibd",".frm",".myd",".pst",".ost",".kdbx",
            ".vhdx",".vhd",".avhdx",".vmdk",".vdi",".qcow2",".exe",".dll",".sys",".msi",".lnk",".ini",".lock",
        };
        static readonly string[] BlockedFolders = { ".git", "node_modules", ".venv", "venv", "__pycache__", ".next", "steamapps", "$Recycle.Bin", "System Volume Information" };

        /// <summary>Permite que o autoteste (que roda numa pasta isolada dentro de %TEMP%) desligue só as checagens de local.</summary>
        public Func<string, string> Blocker = p => BlockReason(p, true);

        public static string BlockReason(string path, bool locationChecks = true)
        {
            var p = PathUtil.Normalize(path);
            if (!locationChecks) goto Content;
            if (PathUtil.IsUnder(p, PathUtil.WindowsDir) || PathUtil.IsUnder(p, PathUtil.ProgramFiles) || PathUtil.IsUnder(p, PathUtil.ProgramFilesX86) || PathUtil.IsUnder(p, PathUtil.ProgramData))
                return "Arquivos de sistema ou de programas instalados não são migrados";
            if (PathUtil.IsUnder(p, PathUtil.LocalAppData) || PathUtil.IsUnder(p, PathUtil.RoamingAppData)) return "Dados de aplicativos (AppData) não são migrados";
            if (PathUtil.IsUnder(p, Path.Combine(PathUtil.LocalAppData, "Google", "DriveFS"))) return "Cache do Google Drive";
            Content:
            foreach (var s in p.Split('\\')) if (BlockedFolders.Any(b => b.Equals(s, StringComparison.OrdinalIgnoreCase))) return "Ambiente de desenvolvimento, repositório ou jogo (" + s + ")";
            var ext = Path.GetExtension(p);
            if (BlockedExt.Contains(ext)) return "Banco de dados, máquina virtual, programa ou arquivo de configuração (" + ext + ") não é migrado automaticamente";
            return null;
        }

        void Save(MigrationJob job) => job.Save(JobDir);

        // ---- 1. Inventário ----
        public MigrationJob Inventory(IEnumerable<string> sources, string destRoot, string myDriveRoot, CancellationToken ct = default)
        {
            var job = new MigrationJob { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6), Created = DateTime.Now, DestRoot = PathUtil.Normalize(destRoot), MyDriveRoot = myDriveRoot };
            foreach (var src0 in sources)
            {
                var src = PathUtil.Normalize(src0);
                job.Sources.Add(src);
                if (PathUtil.IsUnder(src, job.DestRoot) || PathUtil.IsUnder(job.DestRoot, src)) { job.Log.Add("Origem e destino se sobrepõem: " + src); continue; }
                if (File.Exists(src)) AddItem(job, src, Path.GetFileName(src));
                else if (Directory.Exists(src))
                {
                    var baseName = Path.GetFileName(src);
                    var st = new Stack<string>(); st.Push(src);
                    while (st.Count > 0 && !ct.IsCancellationRequested)
                    {
                        var d = st.Pop();
                        if (PathUtil.IsReparse(d) && d != src) { job.Log.Add("Link ou junction não seguido: " + d); continue; }
                        string[] fs, ds;
                        try { fs = Directory.GetFiles(d); ds = Directory.GetDirectories(d); } catch (Exception ex) { job.Log.Add("Sem acesso: " + d + " (" + ex.GetType().Name + ")"); continue; }
                        foreach (var x in ds) st.Push(x);
                        foreach (var f in fs) AddItem(job, f, Path.Combine(baseName, f.Substring(src.Length).TrimStart('\\')));
                    }
                }
            }
            Save(job);
            return job;
        }

        void AddItem(MigrationJob job, string file, string rel)
        {
            AddItemCore(job, file, rel);
        }

        void AddItemCore(MigrationJob job, string file, string rel)
        {
            var it = new MigItem { Source = file, Rel = rel, Dest = Path.Combine(job.DestRoot, rel) };
            var id = SafeFileOps.Identify(file);
            if (id == null) { it.State = MigState.Bloqueado; it.Note = "Não foi possível ler o arquivo"; job.Items.Add(it); return; }
            it.Size = id.Size; it.SourceWrite = id.LastWrite;
            if ((id.Attributes & (Win32.FILE_ATTRIBUTE_REPARSE_POINT | Win32.FILE_ATTRIBUTE_OFFLINE | Win32.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32.FILE_ATTRIBUTE_RECALL_ON_OPEN)) != 0)
            { it.State = MigState.Bloqueado; it.Note = "Link ou arquivo que já está na nuvem"; }
            else if (Blocker(file) is string why) { it.State = MigState.Bloqueado; it.Note = why; }
            job.Items.Add(it);
        }

        /// <summary>Retomada após interrupção: remove só os arquivos parciais criados pelo próprio app.</summary>
        public void Resume(MigrationJob job, IMigrationTarget target)
        {
            foreach (var it in job.Items.Where(i => i.Partial != null))
            {
                try { target.RemoveOwnPartial(it.Partial); job.Log.Add("Parcial removido na retomada: " + it.Partial); } catch (Exception ex) { job.Log.Add("Parcial não removido: " + ex.Message); }
                it.Partial = null;
                if (it.State == MigState.Pendente) it.Note = "Retomado após interrupção";
            }
            Save(job);
        }

        // ---- 2. Cópia em lotes ----
        public int CopyBatch(MigrationJob job, IMigrationTarget target, IProgress<string> progress = null, CancellationToken ct = default)
        {
            if (EmergencyMode()) { job.Log.Add(DateTime.Now + ": espaço crítico no disco; nenhuma transferência iniciada."); Save(job); return 0; }
            long budget = Math.Min(BatchBytes, target.StagingFree() - SafetyMarginBytes);
            int copied = 0;
            foreach (var it in job.Items.Where(i => i.State == MigState.Pendente).ToList())
            {
                if (ct.IsCancellationRequested) break;
                if (it.Size > budget) { if (copied == 0) job.Log.Add(DateTime.Now + ": espaço insuficiente para a próxima cópia (" + Fmt.Bytes(it.Size) + "); mantenha pelo menos " + Fmt.Bytes(SafetyMarginBytes) + " livres além do lote."); break; }
                if (target.Exists(it.Dest)) { it.State = MigState.Conflito; it.Note = "Já existe um item com este nome no destino; nada foi sobrescrito"; Save(job); continue; }
                var cur = SafeFileOps.Identify(it.Source);
                if (cur == null || cur.Size != it.Size || cur.LastWrite != it.SourceWrite) { it.State = MigState.Falhou; it.Note = "O original mudou desde o inventário; inventarie de novo"; Save(job); continue; }
                progress?.Report("Copiando " + it.Rel);
                it.Partial = it.Dest + PartialSuffix;
                Save(job); // registra o parcial antes de criá-lo (retomada segura)
                try
                {
                    string sha, md5;
                    using (var src = new FileStream(Win32.LongPath(it.Source), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                    using (var dst = target.CreateNew(it.Partial))
                    using (var s256 = SHA256.Create())
                    using (var m5 = MD5.Create())
                    {
                        var buf = new byte[1 << 16];
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            s256.TransformBlock(buf, 0, n, null, 0); m5.TransformBlock(buf, 0, n, null, 0);
                            dst.Write(buf, 0, n);
                        }
                        s256.TransformFinalBlock(buf, 0, 0); m5.TransformFinalBlock(buf, 0, 0);
                        sha = Hashing.ToHex(s256.Hash); md5 = Hashing.ToHex(m5.Hash);
                        dst.Flush();
                    }
                    string back;
                    using (var r = target.OpenRead(it.Partial)) back = Hashing.Sha256Stream(r, ct);
                    if (back != sha) throw new IOException("a cópia lida de volta não confere com o original");
                    if (target.Exists(it.Dest)) throw new IOException("apareceu um item com o mesmo nome no destino durante a cópia");
                    target.Rename(it.Partial, it.Dest);
                    it.Partial = null;
                    it.Sha256 = sha; it.Md5 = md5;
                    it.State = MigState.Copiado; it.Note = "Copiado e conferido localmente; aguardando confirmação do envio para a nuvem";
                    budget -= it.Size; copied++;
                }
                catch (Exception ex)
                {
                    try { target.RemoveOwnPartial(it.Partial); } catch { }
                    it.Partial = null;
                    bool full = ex is IOException && (Marshal.GetHRForException(ex) & 0xFFFF) == Win32.ERROR_DISK_FULL;
                    it.State = ex is OperationCanceledException ? MigState.Pendente : MigState.Falhou;
                    it.Note = (full ? "Falta de espaço durante a cópia" : ex is OperationCanceledException ? "Cópia cancelada" : "Falha na cópia: " + ex.Message) + ". O original foi preservado.";
                    if (full) { Save(job); break; }
                }
                Save(job);
            }
            return copied;
        }

        // ---- 3 e 4. Confirmação do envio e integridade ----
        public async Task VerifyCloudAsync(MigrationJob job, ICloudVerifier verifier, CancellationToken ct = default)
        {
            if (verifier == null || !verifier.Available) { job.Log.Add(DateTime.Now + ": API do Google Drive não conectada; o envio não pode ser comprovado e os originais ficam preservados."); Save(job); return; }
            foreach (var it in job.Items.Where(i => i.State == MigState.Copiado || i.State == MigState.NaNuvemSemHash))
            {
                if (ct.IsCancellationRequested) break;
                CloudCheck c;
                try { c = await verifier.CheckAsync(job, it, ct); }
                catch (Exception ex) { it.Note = "Não foi possível consultar a nuvem: " + ex.Message; continue; }
                if (!c.Found) { it.Note = c.Error ?? "Ainda não enviado"; continue; }
                if (c.Size >= 0 && c.Size != it.Size) { it.State = MigState.Divergente; it.Note = "Tamanho na nuvem (" + c.Size + ") diferente do original (" + it.Size + ")"; continue; }
                if (!string.IsNullOrEmpty(c.Sha256)) { if (string.Equals(c.Sha256, it.Sha256, StringComparison.OrdinalIgnoreCase)) { it.State = MigState.Conferido; it.Note = "SHA-256 informado pelo Google confere"; } else { it.State = MigState.Divergente; it.Note = "SHA-256 na nuvem diferente do original"; } }
                else if (!string.IsNullOrEmpty(c.Md5)) { if (string.Equals(c.Md5, it.Md5, StringComparison.OrdinalIgnoreCase)) { it.State = MigState.Conferido; it.Note = "MD5 informado pelo Google confere"; } else { it.State = MigState.Divergente; it.Note = "MD5 na nuvem diferente do original"; } }
                else { it.State = MigState.NaNuvemSemHash; it.Note = "O arquivo está na nuvem, mas o Google não informou soma de verificação: integridade não comprovada"; }
            }
            Save(job);
        }

        // ---- 6. Cópia de segurança independente ----
        public void VerifyBackup(MigrationJob job, string backupRoot, IProgress<string> progress = null, CancellationToken ct = default)
        {
            job.BackupRoot = backupRoot;
            foreach (var it in job.Items.Where(i => i.State == MigState.Conferido))
            {
                if (ct.IsCancellationRequested) break;
                var b = Path.Combine(backupRoot, it.Rel);
                if (!File.Exists(b)) { it.Note = "Sem cópia de segurança em " + b; continue; }
                progress?.Report("Conferindo backup: " + it.Rel);
                try
                {
                    var h = Hashing.Sha256File(b, ct);
                    if (h == it.Sha256) { it.State = MigState.BackupConferido; it.Note = "Nuvem e cópia de segurança conferidas por SHA-256"; }
                    else it.Note = "A cópia de segurança é diferente do original";
                }
                catch (Exception ex) { it.Note = "Não foi possível ler a cópia de segurança: " + ex.Message; }
            }
            Save(job);
        }

        // ---- 7. Remoção do original (com nova autorização explícita) ----
        public List<string> RecycleOriginals(MigrationJob job, bool userAuthorizedAgain)
        {
            var res = new List<string>();
            if (!userAuthorizedAgain) { res.Add("Remoção não autorizada: nada foi feito."); return res; }
            foreach (var it in job.Items.Where(i => i.State == MigState.BackupConferido))
            {
                var r = SafeFileOps.RecycleMigratedOriginal(it.Source, it.Size, it.SourceWrite, it.Sha256);
                if (r.Outcome == OpOutcome.Done) { it.State = MigState.OriginalNaLixeira; it.Note = r.Reason; }
                else it.Note = "Original mantido: " + r.Reason;
                res.Add(it.Rel + ": " + it.Note);
            }
            Save(job);
            return res;
        }
    }
}
