using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SinaisDoPC.Core.Storage
{
    [Flags]
    public enum NodeFlags : ushort
    {
        None = 0,
        Hidden = 1,
        System = 2,
        /// <summary>Pasta gerenciada por um provedor de nuvem (Cloud Files API).</summary>
        Cloud = 8,
        /// <summary>A pasta não pôde ser lida (ex.: acesso negado). Seu conteúdo é desconhecido.</summary>
        Inaccessible = 16,
        Root = 32,
    }

    public sealed class DirNode
    {
        static readonly DirNode[] NoDirs = new DirNode[0];
        static readonly FileItem[] NoFiles = new FileItem[0];

        public string Name;
        public DirNode Parent;
        public DirNode[] Children = NoDirs;        // pastas mantidas (>= limite de exibição)
        public FileItem[] Files = NoFiles;         // arquivos grandes desta pasta
        public long OwnLogical, OwnAlloc;          // arquivos diretamente nesta pasta
        public int OwnFiles;
        public long Logical, Alloc;                // subárvore inteira
        public int FileCount, DirCount;
        public long SmallDirsLogical, SmallDirsAlloc; // subpastas pequenas agrupadas
        public int SmallDirs;
        public long Modified;                      // FILETIME mais recente da subárvore
        public long Created;                       // FILETIME de criação da pasta
        public long CloudLogical;                  // tamanho lógico de arquivos de nuvem na subárvore
        public int CloudFiles;
        public NodeFlags Flags;
        public Classification Class;

        // Estado transitório da varredura.
        internal int Pending;
        internal List<DirNode> TmpChildren;
        internal List<FileItem> TmpFiles;
        internal object ClassState;
        internal int ErrorCode;

        public bool IsInaccessible => (Flags & NodeFlags.Inaccessible) != 0;
        public int Error => ErrorCode;

        public string FullPath
        {
            get
            {
                if (Parent == null) return Name;
                var parts = new List<string>();
                for (var n = this; n != null; n = n.Parent) parts.Add(n.Name);
                parts.Reverse();
                var sb = new StringBuilder(parts[0].TrimEnd('\\'));
                for (int i = 1; i < parts.Count; i++) sb.Append('\\').Append(parts[i]);
                return sb.ToString();
            }
        }

        /// <summary>Bytes de arquivos desta pasta que não aparecem individualmente.</summary>
        public long LooseFilesAlloc => Math.Max(0, OwnAlloc - Files.Sum(f => f.Alloc));
        public int LooseFilesCount => Math.Max(0, OwnFiles - Files.Length);

        public IEnumerable<DirNode> Descendants()
        {
            var st = new Stack<DirNode>();
            st.Push(this);
            while (st.Count > 0)
            {
                var n = st.Pop();
                yield return n;
                foreach (var c in n.Children) st.Push(c);
            }
        }

        public DateTime ModifiedDate => Modified > 0 ? DateTime.FromFileTime(Modified) : DateTime.MinValue;
        public DateTime CreatedDate => Created > 0 ? DateTime.FromFileTime(Created) : DateTime.MinValue;
        public override string ToString() => FullPath;
    }

    public sealed class FileItem
    {
        public string Name;
        public DirNode Dir;
        public long Logical, Alloc;
        public long Created, Modified;
        public uint Attributes, ReparseTag;
        public bool IsCloudFile;
        public Classification Class;
        public string FullPath => Dir.FullPath.TrimEnd('\\') + "\\" + Name;
        public DateTime ModifiedDate => Modified > 0 ? DateTime.FromFileTime(Modified) : DateTime.MinValue;
        public DateTime CreatedDate => Created > 0 ? DateTime.FromFileTime(Created) : DateTime.MinValue;
    }

    public sealed class ExtStat
    {
        public string Ext;
        public long Count, Logical, Alloc;
    }

    /// <summary>Totais exatos por regra de conhecimento (atribuídos arquivo a arquivo durante a varredura).</summary>
    public sealed class RuleStat
    {
        public KnownLocation Rule; // null = não identificado
        public long Count, Logical, Alloc;
    }

    public sealed class LinkInfo
    {
        public string Path;
        public uint Tag;
        public bool IsDirectory;
        public string Kind => Tag == Native.Win32.IO_REPARSE_TAG_MOUNT_POINT ? "Junction / ponto de montagem"
            : Tag == Native.Win32.IO_REPARSE_TAG_SYMLINK ? "Link simbólico"
            : Tag == Native.Win32.IO_REPARSE_TAG_LX_SYMLINK ? "Link simbólico do WSL"
            : Tag == Native.Win32.IO_REPARSE_TAG_APPEXECLINK ? "Alias de execução de aplicativo"
            : Tag == 0 ? "Unidade virtual de nuvem (não varrida)"
            : "Ponto de nova análise 0x" + Tag.ToString("X8");
    }

    public sealed class ScanOptions
    {
        /// <summary>Arquivos a partir deste tamanho são listados individualmente.</summary>
        public long BigFileThreshold = 4L << 20;
        /// <summary>Pastas menores que isto são agrupadas em "pastas pequenas" para poupar memória.</summary>
        public long KeepDirThreshold = 1L << 20;
        public int Workers = 3;
        /// <summary>Modo econômico: threads em prioridade de segundo plano (CPU e E/S reduzidas).</summary>
        public bool Background = true;
        public bool RefineLargeFiles = true;
        public long RefineThreshold = 256L << 20;
        public Func<string, bool> SkipDirectory; // ex.: unidades virtuais de nuvem
        public Classifier Classifier;
    }

    public sealed class ScanProgress
    {
        public long Dirs, Files, Bytes;
        public string Current;
        public TimeSpan Elapsed;
    }

    public sealed class ScanResult
    {
        public string RootPath;
        public bool IsVolumeRoot;
        public Monitoring.VolumeInfo Volume;
        public DirNode Root;
        public DateTime Started, Finished;
        public bool Cancelled;
        public long TotalDirs, TotalFiles;
        public Dictionary<string, ExtStat> Extensions = new Dictionary<string, ExtStat>(StringComparer.OrdinalIgnoreCase);
        public List<FileItem> BigFiles = new List<FileItem>();
        public List<DirNode> Inaccessible = new List<DirNode>();
        public List<LinkInfo> Links = new List<LinkInfo>();
        public List<RuleStat> RuleStats = new List<RuleStat>();
        public long HardLinkDuplicates, HardLinkDuplicateBytes;
        public long CompressedSavings;   // lógico − alocado em arquivos compactados/esparsos/WOF
        public long CloudFiles, CloudLogical, CloudLocalAlloc;
        public long RefinedFiles;
        public int DirErrors;
        public string DedupMethod;
        public long? MftBytes;
        public string MftError;
        public long RecycleBinBytes = -1;
        public long PeakManagedBytes;
        public TimeSpan Duration => Finished - Started;

        public IEnumerable<DirNode> AllDirs() => Root.Descendants();

        public Dictionary<Category, RuleStat> ByCategory()
        {
            var d = new Dictionary<Category, RuleStat>();
            foreach (var s in RuleStats)
            {
                var c = s.Rule?.Category ?? Category.Desconhecido;
                RuleStat t;
                if (!d.TryGetValue(c, out t)) d[c] = t = new RuleStat();
                t.Count += s.Count; t.Logical += s.Logical; t.Alloc += s.Alloc;
            }
            return d;
        }

        public Dictionary<Risk, long> ByRisk()
        {
            var d = new Dictionary<Risk, long>();
            foreach (var s in RuleStats)
            {
                var r = s.Rule?.Risk ?? Risk.Cinza;
                long v; d.TryGetValue(r, out v); d[r] = v + s.Alloc;
            }
            return d;
        }

        public DirNode Find(string path)
        {
            path = PathUtil.Normalize(path);
            if (!PathUtil.IsUnder(path, RootPath)) return null;
            var n = Root;
            var rootNorm = PathUtil.Normalize(RootPath).TrimEnd('\\');
            var rel = path.Length > rootNorm.Length ? path.Substring(rootNorm.Length).Trim('\\') : "";
            if (rel.Length == 0) return n;
            foreach (var part in rel.Split('\\'))
            {
                var c = n.Children.FirstOrDefault(x => x.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                if (c == null) return null;
                n = c;
            }
            return n;
        }
    }
}
