using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using SinaisDoPC.Core.Native;
using SinaisDoPC.Core.Safety;

namespace SinaisDoPC.Core.Duplicates
{
    public sealed class DupCopy
    {
        public string Path;
        public long Size;
        public DateTime Created, Modified;
        /// <summary>Motivo para preservar esta cópia (pertence a programa, projeto, backup, repositório ou sistema), ou null.</summary>
        public string PreserveReason;
    }

    public sealed class DupGroup
    {
        public string Sha256;
        public long Size;
        public List<DupCopy> Copies = new List<DupCopy>();
        public long Wasted => Size * (Copies.Count - 1);
        public bool AllPersonal => Copies.All(c => c.PreserveReason == null);
    }

    public sealed class DupResult
    {
        public List<DupGroup> Groups = new List<DupGroup>();
        public long FilesSeen, FilesHashed, BytesHashed;
        public int HardLinkPairs;
        public List<string> Errors = new List<string>();
        public bool Cancelled;
        public long Wasted => Groups.Sum(g => g.Wasted);
    }

    /// <summary>
    /// Identificador de duplicados. Igualdade só por conteúdo: mesmo tamanho, depois hash parcial e,
    /// por fim, SHA-256 do arquivo inteiro. Nunca exclui nada; arquivos de nuvem não são lidos
    /// (para não provocar download) e hard links do mesmo arquivo não contam como duplicados.
    /// </summary>
    public sealed class DuplicateFinder
    {
        public long MinSize = 1L << 20;

        public DupResult Find(IEnumerable<string> folders, IProgress<string> progress = null, CancellationToken ct = default)
        {
            var res = new DupResult();
            Win32.SetThreadPriority(Win32.GetCurrentThread(), Win32.THREAD_MODE_BACKGROUND_BEGIN);
            try
            {
                var bySize = new Dictionary<long, List<FileIdentity>>();
                foreach (var root in folders.Where(Directory.Exists).Select(PathUtil.Normalize).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var st = new Stack<string>(); st.Push(root);
                    while (st.Count > 0)
                    {
                        if (ct.IsCancellationRequested) { res.Cancelled = true; return res; }
                        var d = st.Pop();
                        string[] files, dirs;
                        try { files = Directory.GetFiles(d); dirs = Directory.GetDirectories(d); }
                        catch (Exception ex) { res.Errors.Add(d + ": " + ex.GetType().Name); continue; }
                        foreach (var sd in dirs) if (!PathUtil.IsReparse(sd)) st.Push(sd);
                        foreach (var f in files)
                        {
                            uint a = Win32.GetFileAttributes(Win32.LongPath(f));
                            if (a == Win32.INVALID_FILE_ATTRIBUTES) continue;
                            if ((a & (Win32.FILE_ATTRIBUTE_REPARSE_POINT | Win32.FILE_ATTRIBUTE_OFFLINE | Win32.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32.FILE_ATTRIBUTE_RECALL_ON_OPEN)) != 0) continue;
                            var id = SafeFileOps.Identify(f);
                            if (id == null || id.Size < MinSize) continue;
                            res.FilesSeen++;
                            List<FileIdentity> l;
                            if (!bySize.TryGetValue(id.Size, out l)) bySize[id.Size] = l = new List<FileIdentity>();
                            l.Add(id);
                        }
                        progress?.Report("Listando: " + d);
                    }
                }

                foreach (var kv in bySize.Where(k => k.Value.Count > 1).OrderByDescending(k => k.Key))
                {
                    if (ct.IsCancellationRequested) { res.Cancelled = true; break; }
                    // Hard links: o mesmo arquivo com dois nomes não é duplicado.
                    var unique = kv.Value.GroupBy(i => (i.VolumeSerial, i.FileIndex)).Select(g => { if (g.Count() > 1) res.HardLinkPairs++; return g.First(); }).ToList();
                    if (unique.Count < 2) continue;
                    var byPartial = unique.GroupBy(i => Partial(i.Path, i.Size)).Where(g => g.Key != null && g.Count() > 1);
                    foreach (var pg in byPartial)
                    {
                        var byFull = new Dictionary<string, List<FileIdentity>>();
                        foreach (var i in pg)
                        {
                            if (ct.IsCancellationRequested) { res.Cancelled = true; break; }
                            progress?.Report("Calculando SHA-256: " + i.Path);
                            string h;
                            try { h = Hashing.Sha256File(i.Path, ct); res.FilesHashed++; res.BytesHashed += i.Size; }
                            catch (Exception ex) { res.Errors.Add(i.Path + ": " + ex.GetType().Name); continue; }
                            List<FileIdentity> l;
                            if (!byFull.TryGetValue(h, out l)) byFull[h] = l = new List<FileIdentity>();
                            l.Add(i);
                        }
                        foreach (var g in byFull.Where(x => x.Value.Count > 1))
                        {
                            var grp = new DupGroup { Sha256 = g.Key, Size = kv.Key };
                            foreach (var i in g.Value)
                                grp.Copies.Add(new DupCopy { Path = i.Path, Size = i.Size, Created = DateTime.FromFileTime(i.Created), Modified = DateTime.FromFileTime(i.LastWrite), PreserveReason = PreserveReason(i.Path) });
                            res.Groups.Add(grp);
                        }
                    }
                }
            }
            finally { Win32.SetThreadPriority(Win32.GetCurrentThread(), Win32.THREAD_MODE_BACKGROUND_END); }
            res.Groups = res.Groups.OrderByDescending(g => g.Wasted).ToList();
            return res;
        }

        /// <summary>SHA-256 do primeiro e do último bloco de 64 KB (filtro rápido; não decide sozinho).</summary>
        static string Partial(string path, long size)
        {
            try
            {
                using (var fs = new FileStream(Win32.LongPath(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[65536];
                    int n = fs.Read(buf, 0, buf.Length);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    if (size > buf.Length * 2) { fs.Seek(-buf.Length, SeekOrigin.End); n = fs.Read(buf, 0, buf.Length); sha.TransformBlock(buf, 0, n, null, 0); }
                    sha.TransformFinalBlock(buf, 0, 0);
                    return Hashing.ToHex(sha.Hash);
                }
            }
            catch { return null; }
        }

        static readonly string[] BackupHints = { "backup", "backups", "bkp", "cópia de segurança", "copia de seguranca", "filehistory", "mobilesync" };

        /// <summary>Contextos em que uma cópia deve ser preservada mesmo sendo idêntica a outra.</summary>
        public static string PreserveReason(string path)
        {
            var p = PathUtil.Normalize(path);
            if (PathUtil.IsUnder(p, PathUtil.WindowsDir)) return "Arquivo do Windows";
            if (PathUtil.IsUnder(p, PathUtil.ProgramFiles) || PathUtil.IsUnder(p, PathUtil.ProgramFilesX86) || PathUtil.IsUnder(p, Path.Combine(PathUtil.LocalAppData, "Programs")))
                return "Pertence a um programa instalado";
            if (PathUtil.IsUnder(p, PathUtil.ProgramData) || PathUtil.IsUnder(p, PathUtil.LocalAppData) || PathUtil.IsUnder(p, PathUtil.RoamingAppData))
                return "Dados de aplicativo (AppData/ProgramData)";
            var segs = p.Split('\\');
            foreach (var s in segs)
            {
                if (s.Equals(".git", StringComparison.OrdinalIgnoreCase) || s.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || s.Equals(".venv", StringComparison.OrdinalIgnoreCase) || s.Equals("venv", StringComparison.OrdinalIgnoreCase))
                    return "Dentro de repositório ou ambiente de projeto (" + s + ")";
                if (BackupHints.Any(h => s.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0)) return "Dentro de pasta de backup (" + s + ")";
                if (s.Equals("steamapps", StringComparison.OrdinalIgnoreCase)) return "Arquivo de jogo";
            }
            // Pasta de projeto: algum ancestral tem .git ou arquivo de projeto.
            var d = Path.GetDirectoryName(p);
            for (int i = 0; i < 8 && d != null; i++)
            {
                try
                {
                    if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) return "Dentro de um repositório Git (" + d + ")";
                    if (File.Exists(Path.Combine(d, "package.json")) || Directory.GetFiles(d, "*.sln").Length > 0) return "Dentro de um projeto de software (" + d + ")";
                }
                catch { }
                d = Path.GetDirectoryName(d);
            }
            return null;
        }
    }
}
