using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Storage
{
    /// <summary>
    /// Varredura somente leitura de uma unidade ou pasta.
    ///
    /// Regras de precisão:
    /// - Lê os diretórios com GetFileInformationByHandleEx(FileIdExtdDirectoryInfo), que devolve
    ///   tamanho lógico, espaço alocado, atributos, marca de reparse e o identificador do arquivo
    ///   sem abrir nenhum arquivo. Assim nenhum arquivo de nuvem é baixado durante a análise.
    /// - Junctions, links simbólicos e pontos de montagem não são seguidos (evita contagem dupla e laços).
    /// - Hard links: o mesmo identificador de arquivo só é contabilizado uma vez.
    /// - Arquivos compactados, esparsos ou com compactação WOF têm o espaço real lido com
    ///   GetCompressedFileSize, exceto se forem arquivos de nuvem (para nunca provocar download).
    ///
    /// Memória: cada pasta é fechada assim que toda a sua subárvore termina; subpastas menores que
    /// ScanOptions.KeepDirThreshold são agrupadas, e a classificação é feita durante a varredura.
    /// </summary>
    public sealed class VolumeScanner
    {
        readonly ScanOptions _opt;
        readonly Classifier _cls;
        public VolumeScanner(ScanOptions opt = null) { _opt = opt ?? new ScanOptions(); _cls = _opt.Classifier; }

        readonly object _stackLock = new object();
        readonly Stack<DirNode> _stack = new Stack<DirNode>();
        int _toScan;
        long _dirs, _files, _bytes, _hardDup, _hardDupBytes, _compSavings, _refined, _cloudFiles, _cloudLogical, _cloudAlloc;
        int _dirErrors;
        volatile string _current;
        readonly List<WorkerState> _workers = new List<WorkerState>();
        IdSet _ids;
        DirNode _root;
        readonly ManualResetEventSlim _rootDone = new ManualResetEventSlim(false);

        sealed class WorkerState
        {
            public readonly Dictionary<string, ExtStat> Ext = new Dictionary<string, ExtStat>(StringComparer.OrdinalIgnoreCase);
            public readonly List<FileItem> Big = new List<FileItem>();
            public readonly List<DirNode> Inaccessible = new List<DirNode>();
            public readonly List<LinkInfo> Links = new List<LinkInfo>();
            public readonly Dictionary<object, RuleStat> Rules = new Dictionary<object, RuleStat>();
            public IntPtr Buffer;
            public bool UseBothInfo;
            public readonly List<RawEntry> Entries = new List<RawEntry>(256);
        }

        struct RawEntry
        {
            public string Name;
            public uint Attr, Tag;
            public ulong IdLo, IdHi;
            public long Created, Written, Eof, Alloc;
        }

        static readonly HashSet<string> ProjectMarkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", "package.json", "pyproject.toml", "Cargo.toml", "go.mod", "composer.json", "pom.xml",
            "build.gradle", "build.gradle.kts", "CMakeLists.txt", "requirements.txt", "Gemfile", "pubspec.yaml", "deno.json",
        };

        static readonly object NullRuleKey = new object();
        const int BufSize = 64 * 1024;

        public ScanResult Scan(string rootPath, IProgress<ScanProgress> progress = null, CancellationToken ct = default)
        {
            rootPath = PathUtil.Normalize(rootPath);
            if (rootPath.Length == 2 && rootPath[1] == ':') rootPath += "\\";
            var result = new ScanResult { RootPath = rootPath, Started = DateTime.Now };
            result.IsVolumeRoot = rootPath.Length == 3 && rootPath.EndsWith(":\\");
            result.Volume = Monitoring.VolumeInfo.LocalVolumes().FirstOrDefault(v => rootPath.StartsWith(v.Root, StringComparison.OrdinalIgnoreCase));
            bool ntfs = result.Volume != null && result.Volume.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
            _ids = ntfs ? (IdSet)new NtfsRecordBitmap() : new HashIdSet();
            result.DedupMethod = ntfs ? "mapa de bits por registro da MFT (NTFS)" : "conjunto de identificadores de arquivo";

            uint rootAttr = Win32.GetFileAttributes(Win32.LongPath(rootPath));
            if (rootAttr == Win32.INVALID_FILE_ATTRIBUTES) throw new DirectoryNotFoundException("Pasta não encontrada: " + rootPath);
            var root = new DirNode { Name = rootPath, Flags = NodeFlags.Root };
            if (_cls != null) { Classification c; root.ClassState = _cls.Start(rootPath, out c); root.Class = c; }
            result.Root = _root = root;
            _stack.Push(root);
            _toScan = 1;

            int n = Math.Max(1, Math.Min(8, _opt.Workers));
            var threads = new List<Thread>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                var ws = new WorkerState { Buffer = Marshal.AllocHGlobal(BufSize) };
                _workers.Add(ws);
                var t = new Thread(() => Worker(ws, ct)) { IsBackground = true, Name = "varredura-" + i, Priority = ThreadPriority.BelowNormal };
                threads.Add(t);
                t.Start();
            }
            long peak = 0;
            while (!threads.All(t => t.Join(250)))
            {
                peak = Math.Max(peak, GC.GetTotalMemory(false));
                progress?.Report(new ScanProgress { Dirs = Interlocked.Read(ref _dirs), Files = Interlocked.Read(ref _files), Bytes = Interlocked.Read(ref _bytes), Current = _current, Elapsed = sw.Elapsed });
            }
            foreach (var w in _workers) Marshal.FreeHGlobal(w.Buffer);
            result.PeakManagedBytes = Math.Max(peak, GC.GetTotalMemory(false));
            result.Cancelled = ct.IsCancellationRequested || !_rootDone.IsSet;

            var ruleAgg = new Dictionary<object, RuleStat>();
            foreach (var w in _workers)
            {
                foreach (var kv in w.Ext)
                {
                    ExtStat e;
                    if (!result.Extensions.TryGetValue(kv.Key, out e)) { e = new ExtStat { Ext = kv.Key }; result.Extensions[kv.Key] = e; }
                    e.Count += kv.Value.Count; e.Logical += kv.Value.Logical; e.Alloc += kv.Value.Alloc;
                }
                result.BigFiles.AddRange(w.Big);
                result.Inaccessible.AddRange(w.Inaccessible);
                result.Links.AddRange(w.Links);
                foreach (var kv in w.Rules)
                {
                    RuleStat s;
                    if (!ruleAgg.TryGetValue(kv.Key, out s)) ruleAgg[kv.Key] = s = new RuleStat { Rule = kv.Value.Rule };
                    s.Count += kv.Value.Count; s.Logical += kv.Value.Logical; s.Alloc += kv.Value.Alloc;
                }
            }
            result.RuleStats = ruleAgg.Values.OrderByDescending(x => x.Alloc).ToList();
            result.BigFiles.Sort((a, b) => b.Alloc.CompareTo(a.Alloc));
            result.HardLinkDuplicates = _hardDup;
            result.HardLinkDuplicateBytes = _hardDupBytes;
            result.CompressedSavings = _compSavings;
            result.RefinedFiles = _refined;
            result.DirErrors = _dirErrors;
            result.TotalDirs = _dirs;
            result.TotalFiles = _files;
            result.CloudFiles = _cloudFiles; result.CloudLogical = _cloudLogical; result.CloudLocalAlloc = _cloudAlloc;
            _ids = null;

            if (result.IsVolumeRoot) ReadVolumeExtras(result);
            result.Finished = DateTime.Now;
            progress?.Report(new ScanProgress { Dirs = _dirs, Files = _files, Bytes = root.Alloc, Current = null, Elapsed = sw.Elapsed });
            return result;
        }

        void Worker(WorkerState ws, CancellationToken ct)
        {
            if (_opt.Background) Win32.SetThreadPriority(Win32.GetCurrentThread(), Win32.THREAD_MODE_BACKGROUND_BEGIN);
            try
            {
                while (true)
                {
                    DirNode node;
                    lock (_stackLock)
                    {
                        while (_stack.Count == 0 && _toScan > 0 && !ct.IsCancellationRequested)
                            Monitor.Wait(_stackLock, 100);
                        if (_stack.Count == 0 || ct.IsCancellationRequested) { Monitor.PulseAll(_stackLock); return; }
                        node = _stack.Pop();
                    }
                    try { ScanDir(ws, node, ct); }
                    catch (Exception ex)
                    {
                        node.Flags |= NodeFlags.Inaccessible; node.ErrorCode = -1;
                        AppLog.Error("varredura", ex);
                    }
                    lock (_stackLock)
                    {
                        _toScan--;
                        if (_toScan == 0) Monitor.PulseAll(_stackLock);
                    }
                }
            }
            finally
            {
                if (_opt.Background) Win32.SetThreadPriority(Win32.GetCurrentThread(), Win32.THREAD_MODE_BACKGROUND_END);
            }
        }

        void ScanDir(WorkerState ws, DirNode node, CancellationToken ct)
        {
            string path = node.FullPath;
            _current = path;
            Interlocked.Increment(ref _dirs);
            var children = new List<DirNode>();
            using (var h = Win32.CreateFile(Win32.LongPath(path.EndsWith("\\") ? path : path + "\\"), Win32.FILE_LIST_DIRECTORY | Win32.SYNCHRONIZE,
                Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE | Win32.FILE_SHARE_DELETE, IntPtr.Zero, Win32.OPEN_EXISTING,
                Win32.FILE_FLAG_BACKUP_SEMANTICS | Win32.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    MarkInaccessible(ws, node, Marshal.GetLastWin32Error());
                }
                else
                {
                    bool first = true;
                    while (!ct.IsCancellationRequested)
                    {
                        var cls = ws.UseBothInfo ? Win32.FILE_INFO_BY_HANDLE_CLASS.FileIdBothDirectoryInfo : Win32.FILE_INFO_BY_HANDLE_CLASS.FileIdExtdDirectoryInfo;
                        if (!Win32.GetFileInformationByHandleEx(h, cls, ws.Buffer, BufSize))
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err == Win32.ERROR_NO_MORE_FILES) break;
                            if (first && !ws.UseBothInfo && (err == Win32.ERROR_INVALID_PARAMETER || err == Win32.ERROR_NOT_SUPPORTED))
                            {
                                ws.UseBothInfo = true; // sistemas de arquivos sem FileIdExtdDirectoryInfo (ex.: FAT/exFAT)
                                continue;
                            }
                            MarkInaccessible(ws, node, err);
                            break;
                        }
                        first = false;
                        ParseBuffer(ws);
                    }
                }
            }
            if (ct.IsCancellationRequested) return;
            ProcessEntries(ws, node, path, children);
            var toPush = children.Where(c => !c.IsInaccessible).ToList();
            node.TmpChildren = children;
            node.Pending = toPush.Count + 1; // +1: a própria pasta, liberada abaixo
            if (toPush.Count > 0)
            {
                lock (_stackLock)
                {
                    _toScan += toPush.Count;
                    for (int i = toPush.Count - 1; i >= 0; i--) _stack.Push(toPush[i]);
                    Monitor.PulseAll(_stackLock);
                }
            }
            Release(node);
        }

        void MarkInaccessible(WorkerState ws, DirNode node, int err)
        {
            node.ErrorCode = err;
            node.Flags |= NodeFlags.Inaccessible;
            Interlocked.Increment(ref _dirErrors);
            ws.Inaccessible.Add(node);
        }

        void Release(DirNode node)
        {
            while (node != null)
            {
                if (Interlocked.Decrement(ref node.Pending) != 0) return;
                var parent = Complete(node);
                node = parent;
            }
        }

        /// <summary>Fecha uma pasta cuja subárvore inteira terminou: soma totais, poda e repassa ao pai.</summary>
        DirNode Complete(DirNode n)
        {
            lock (n)
            {
                n.Logical += n.OwnLogical;
                n.Alloc += n.OwnAlloc;
                n.FileCount += n.OwnFiles;
                if (n.TmpChildren != null)
                {
                    var keep = new List<DirNode>();
                    foreach (var c in n.TmpChildren)
                    {
                        if (c.Alloc >= _opt.KeepDirThreshold || c.IsInaccessible || c.Parent == null) keep.Add(c);
                        else
                        {
                            n.SmallDirs += 1 + c.DirCount;
                            n.SmallDirsAlloc += c.Alloc;
                            n.SmallDirsLogical += c.Logical;
                        }
                    }
                    keep.Sort((a, b) => b.Alloc.CompareTo(a.Alloc));
                    n.Children = keep.ToArray();
                    n.TmpChildren = null;
                }
                if (n.TmpFiles != null)
                {
                    n.TmpFiles.Sort((a, b) => b.Alloc.CompareTo(a.Alloc));
                    n.Files = n.TmpFiles.ToArray();
                    n.TmpFiles = null;
                }
                n.ClassState = null;
            }
            var p = n.Parent;
            if (p == null) { _rootDone.Set(); return null; }
            lock (p)
            {
                p.Logical += n.Logical;
                p.Alloc += n.Alloc;
                p.FileCount += n.FileCount;
                p.DirCount += n.DirCount + 1;
                p.CloudFiles += n.CloudFiles;
                p.CloudLogical += n.CloudLogical;
                if (n.Modified > p.Modified) p.Modified = n.Modified;
            }
            return p;
        }

        void ProcessEntries(WorkerState ws, DirNode node, string nodePath, List<DirNode> children)
        {
            var list = ws.Entries;
            // Projeto de software: pasta comum (não de programa nem de dependências) com marcadores de projeto.
            if (_cls != null && ProjectRule != null && IsProjectCandidate(node.Class))
            {
                foreach (var e in list)
                {
                    bool marker = ProjectMarkers.Contains(e.Name)
                        || e.Name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                        || e.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
                    if (marker) { node.Class = _cls.ProjectClass(ProjectRule); break; }
                }
            }
            foreach (var e in list)
            {
                if ((e.Attr & Win32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    AddDir(ws, node, nodePath, children, e.Name, e.Attr, e.Tag, e.Created, e.Written);
                else
                    AddFile(ws, node, nodePath, e.Name, e.Attr, e.Tag, e.IdLo, e.IdHi, e.Created, e.Written, e.Eof, e.Alloc);
            }
            list.Clear();
        }

        /// <summary>Regra usada para pastas reconhecidas como projetos de software (definida pela base).</summary>
        public KnownLocation ProjectRule = KnowledgeBase.ProjectRule;

        static bool IsProjectCandidate(Classification c)
        {
            if (c?.Rule == null) return true;
            var r = c.Rule;
            if (r.Strict) return false;
            return r.Category == Category.DadosPessoais || r.Category == Category.Nuvem || r.Id == KnowledgeBase.ProjectRule.Id;
        }

        void ParseBuffer(WorkerState ws)
        {
            IntPtr p = ws.Buffer;
            bool both = ws.UseBothInfo;
            while (true)
            {
                int next = Marshal.ReadInt32(p, 0);
                long created = Marshal.ReadInt64(p, 8);
                long written = Marshal.ReadInt64(p, 24);
                long eof = Marshal.ReadInt64(p, 40);
                long alloc = Marshal.ReadInt64(p, 48);
                uint attr = (uint)Marshal.ReadInt32(p, 56);
                int nameLen = Marshal.ReadInt32(p, 60);
                uint tag;
                ulong idLo, idHi;
                string name;
                if (!both)
                {
                    tag = (uint)Marshal.ReadInt32(p, 68);
                    idLo = (ulong)Marshal.ReadInt64(p, 72); idHi = (ulong)Marshal.ReadInt64(p, 80);
                    name = Marshal.PtrToStringUni(p + 88, nameLen / 2);
                }
                else
                {
                    tag = (attr & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 ? (uint)Marshal.ReadInt32(p, 64) : 0;
                    idLo = (ulong)Marshal.ReadInt64(p, 96); idHi = 0;
                    name = Marshal.PtrToStringUni(p + 104, nameLen / 2);
                }

                if (name != "." && name != "..")
                    ws.Entries.Add(new RawEntry { Name = name, Attr = attr, Tag = tag, IdLo = idLo, IdHi = idHi, Created = created, Written = written, Eof = eof, Alloc = alloc });
                if (next == 0) break;
                p += next;
            }
        }

        void AddDir(WorkerState ws, DirNode parent, string parentPath, List<DirNode> children, string name, uint attr, uint tag, long created, long written)
        {
            string full = parentPath.TrimEnd('\\') + "\\" + name;
            bool cloud = false;
            if ((attr & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                if (Win32.IsCloudTag(tag)) cloud = true;
                else
                {
                    ws.Links.Add(new LinkInfo { Path = full, Tag = tag, IsDirectory = true });
                    return; // não segue junctions, links simbólicos nem pontos de montagem
                }
            }
            if (_opt.SkipDirectory != null && _opt.SkipDirectory(full))
            {
                ws.Links.Add(new LinkInfo { Path = full, Tag = 0, IsDirectory = true });
                return;
            }
            var d = new DirNode { Name = name, Parent = parent, Created = created, Modified = written };
            if ((attr & Win32.FILE_ATTRIBUTE_HIDDEN) != 0) d.Flags |= NodeFlags.Hidden;
            if ((attr & Win32.FILE_ATTRIBUTE_SYSTEM) != 0) d.Flags |= NodeFlags.System;
            if (cloud || (parent.Flags & NodeFlags.Cloud) != 0) d.Flags |= NodeFlags.Cloud;
            if (_cls != null)
            {
                Classification c;
                d.ClassState = _cls.Child(parent.ClassState as Classifier.State, parent.Class, name, () => full, out c);
                d.Class = c;
            }
            children.Add(d);
        }

        void AddFile(WorkerState ws, DirNode dir, string dirPath, string name, uint attr, uint tag, ulong idLo, ulong idHi, long created, long written, long eof, long alloc)
        {
            Interlocked.Increment(ref _files);
            bool cloud = Win32.IsCloudTag(tag) || (attr & (Win32.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32.FILE_ATTRIBUTE_RECALL_ON_OPEN | Win32.FILE_ATTRIBUTE_OFFLINE)) != 0;
            bool isLink = (attr & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 && Win32.IsNameSurrogate(tag) && !cloud;

            if (isLink)
            {
                // Link simbólico de arquivo: o tamanho pertence ao destino, não a este item.
                ws.Links.Add(new LinkInfo { Path = dirPath.TrimEnd('\\') + "\\" + name, Tag = tag });
                return;
            }
            if (!cloud && ((attr & (Win32.FILE_ATTRIBUTE_COMPRESSED | Win32.FILE_ATTRIBUTE_SPARSE_FILE)) != 0 || tag == Win32.IO_REPARSE_TAG_WOF || tag == Win32.IO_REPARSE_TAG_DEDUP))
            {
                uint hi;
                uint lo = Win32.GetCompressedFileSize(Win32.LongPath(dirPath.TrimEnd('\\') + "\\" + name), out hi);
                if (!(lo == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0))
                {
                    long real = ((long)hi << 32) | lo;
                    if (real < alloc || alloc == 0) { Interlocked.Add(ref _compSavings, Math.Max(0, eof - real)); alloc = real; }
                }
            }
            else if (!cloud && _opt.RefineLargeFiles && eof >= _opt.RefineThreshold)
            {
                // Para arquivos muito grandes, confirma o tamanho no próprio arquivo: a entrada do
                // diretório pode estar desatualizada enquanto o arquivo está aberto para gravação.
                using (var fh = Win32.CreateFile(Win32.LongPath(dirPath.TrimEnd('\\') + "\\" + name), Win32.FILE_READ_ATTRIBUTES,
                    Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE | Win32.FILE_SHARE_DELETE, IntPtr.Zero, Win32.OPEN_EXISTING,
                    Win32.FILE_FLAG_OPEN_REPARSE_POINT | Win32.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero))
                {
                    Win32.FILE_STANDARD_INFO si;
                    if (!fh.IsInvalid && Win32.GetFileStandardInfo(fh, Win32.FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo, out si, (uint)Marshal.SizeOf(typeof(Win32.FILE_STANDARD_INFO))))
                    {
                        eof = si.EndOfFile; alloc = si.AllocationSize;
                        Interlocked.Increment(ref _refined);
                    }
                }
            }

            if ((idLo != 0 || idHi != 0) && !_ids.Add(idLo, idHi))
            {
                // Outro nome (hard link) de um arquivo já contado.
                Interlocked.Increment(ref _hardDup);
                Interlocked.Add(ref _hardDupBytes, alloc);
                dir.OwnFiles++;
                return;
            }

            dir.OwnFiles++;
            dir.OwnLogical += eof;
            dir.OwnAlloc += alloc;
            if (cloud)
            {
                dir.CloudFiles++; dir.CloudLogical += eof;
                Interlocked.Increment(ref _cloudFiles); Interlocked.Add(ref _cloudLogical, eof); Interlocked.Add(ref _cloudAlloc, alloc);
            }
            if (written > dir.Modified) dir.Modified = written;
            Interlocked.Add(ref _bytes, alloc);

            string ext = PathUtil.Ext(name);
            ExtStat e;
            if (!ws.Ext.TryGetValue(ext, out e)) { e = new ExtStat { Ext = ext }; ws.Ext[ext] = e; }
            e.Count++; e.Logical += eof; e.Alloc += alloc;

            Classification fc = dir.Class;
            if (_cls != null) fc = _cls.ForFile(dir.ClassState as Classifier.State, dir.Class, name);
            object key = (object)fc?.Rule ?? NullRuleKey;
            RuleStat rs;
            if (!ws.Rules.TryGetValue(key, out rs)) ws.Rules[key] = rs = new RuleStat { Rule = fc?.Rule };
            rs.Count++; rs.Logical += eof; rs.Alloc += alloc;

            if (eof >= _opt.BigFileThreshold || alloc >= _opt.BigFileThreshold)
            {
                var f = new FileItem
                {
                    Name = name, Dir = dir, Logical = eof, Alloc = alloc, Created = created, Modified = written,
                    Attributes = attr, ReparseTag = tag, IsCloudFile = cloud, Class = fc,
                };
                (dir.TmpFiles ?? (dir.TmpFiles = new List<FileItem>())).Add(f);
                ws.Big.Add(f);
            }
        }

        /// <summary>Informações do volume que ajudam a explicar a diferença entre o varrido e o ocupado.</summary>
        static void ReadVolumeExtras(ScanResult r)
        {
            try
            {
                var info = new Win32.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(Win32.SHQUERYRBINFO)) };
                if (Win32.SHQueryRecycleBin(r.RootPath, ref info) == 0) r.RecycleBinBytes = info.i64Size;
            }
            catch { }
            try
            {
                using (var h = Win32.CreateFile(@"\\.\" + r.RootPath.Substring(0, 2), 0, Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) { r.MftError = "Sem permissão para consultar o volume."; return; }
                    IntPtr buf = Marshal.AllocHGlobal(128);
                    try
                    {
                        uint ret;
                        if (Win32.DeviceIoControl(h, Win32.FSCTL_GET_NTFS_VOLUME_DATA, IntPtr.Zero, 0, buf, 128, out ret, IntPtr.Zero))
                            r.MftBytes = Marshal.ReadInt64(buf, 56); // MftValidDataLength
                        else r.MftError = "O Windows só informa o tamanho da tabela de arquivos (MFT) para administradores.";
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            catch (Exception ex) { r.MftError = ex.Message; }
        }

        // ------- Conjuntos de identificadores para descontar hard links -------

        abstract class IdSet { public abstract bool Add(ulong lo, ulong hi); }

        /// <summary>
        /// No NTFS, os 48 bits baixos do identificador são o número do registro na MFT, único entre
        /// arquivos existentes. Um mapa de bits por registro usa ~1 bit por arquivo.
        /// </summary>
        sealed class NtfsRecordBitmap : IdSet
        {
            const int PageBits = 1 << 20;
            long[][] _pages = new long[64][];
            readonly object _grow = new object();
            readonly HashIdSet _fallback = new HashIdSet();

            public override bool Add(ulong lo, ulong hi)
            {
                if (hi != 0) return _fallback.Add(lo, hi);
                long rec = (long)(lo & 0x0000FFFFFFFFFFFFUL);
                long page = rec / PageBits;
                if (page > int.MaxValue / 2) return _fallback.Add(lo, hi);
                var pages = _pages;
                if (page >= pages.Length || pages[page] == null)
                {
                    lock (_grow)
                    {
                        pages = _pages;
                        if (page >= pages.Length)
                        {
                            var np = new long[Math.Max(pages.Length * 2, page + 1)][];
                            Array.Copy(pages, np, pages.Length);
                            _pages = pages = np;
                        }
                        if (pages[page] == null) pages[page] = new long[PageBits / 64];
                    }
                    pages = _pages;
                }
                var arr = pages[page];
                int bit = (int)(rec % PageBits);
                long mask = 1L << (bit & 63);
                int idx = bit >> 6;
                while (true)
                {
                    long cur = Volatile.Read(ref arr[idx]);
                    if ((cur & mask) != 0) return false;
                    if (Interlocked.CompareExchange(ref arr[idx], cur | mask, cur) == cur) return true;
                }
            }
        }

        sealed class HashIdSet : IdSet
        {
            readonly HashSet<ulong>[] _sets = Enumerable.Range(0, 64).Select(_ => new HashSet<ulong>()).ToArray();
            public override bool Add(ulong lo, ulong hi)
            {
                ulong id = hi == 0 ? lo : (lo * 0x9E3779B97F4A7C15UL) ^ hi;
                var set = _sets[(int)(id % 64)];
                lock (set) return set.Add(id);
            }
        }
    }
}
