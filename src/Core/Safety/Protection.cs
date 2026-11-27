using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Safety
{
    /// <summary>
    /// Proteções obrigatórias. São verificadas na camada que executa operações de arquivo
    /// (SafeFileOps), não só na interface: nenhuma regra de limpeza consegue contorná-las.
    /// </summary>
    public sealed class ProtectionPolicy
    {
        /// <summary>Extensões sempre protegidas, em qualquer local (documentos, mídia, código, bancos, chaves...).</summary>
        public static readonly HashSet<string> ProtectedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // documentos e planilhas
            ".doc",".docx",".docm",".dot",".dotx",".odt",".rtf",".pdf",".txt",".md",".tex",".pages",".xls",".xlsx",".xlsm",".xlsb",".ods",".csv",
            ".ppt",".pptx",".pptm",".odp",".key",".numbers",".one",".epub",".xps",".oxps",".vsdx",".pub",".asd",".wbk",
            // e-mail e conversas
            ".pst",".ost",".msg",".eml",".mbox",".jsonl",
            // imagens
            ".jpg",".jpeg",".jpe",".png",".gif",".bmp",".tif",".tiff",".webp",".heic",".heif",".avif",".raw",".cr2",".cr3",".nef",".arw",".dng",".orf",".rw2",".raf",".psd",".psb",".ai",".svg",".xcf",".kra",".indd",".afphoto",".afdesign",".cdr",".fig",".sketch",".ico",
            // vídeo
            ".mp4",".mov",".avi",".mkv",".wmv",".m4v",".webm",".mts",".m2ts",".3gp",".flv",".mpg",".mpeg",".vob",".prproj",".aep",".drp",
            // áudio
            ".mp3",".wav",".flac",".aac",".m4a",".ogg",".wma",".opus",".aiff",".aif",".mid",".midi",".als",".flp",
            // código e projetos
            ".c",".h",".cc",".cpp",".hpp",".cs",".java",".kt",".kts",".py",".ipynb",".js",".mjs",".cjs",".ts",".tsx",".jsx",".go",".rs",".rb",".php",".swift",".m",".mm",
            ".sql",".sh",".ps1",".psm1",".bat",".cmd",".vb",".fs",".scala",".dart",".lua",".r",".vue",".svelte",".html",".htm",".css",".scss",".sass",".less",
            ".json",".yaml",".yml",".toml",".xml",".ini",".cfg",".conf",".env",".config",".properties",".gradle",".sln",".csproj",".vcxproj",".pbxproj",".lock",
            // bancos de dados
            ".db",".sqlite",".sqlite3",".db3",".mdb",".accdb",".dbf",".ldf",".mdf",".ndf",".frm",".ibd",".myd",".realm",".kdb",
            // chaves, certificados e senhas
            ".pem",".pfx",".p12",".cer",".crt",".der",".kdbx",".ppk",".asc",".gpg",".pgp",".jks",".keystore",".pub",".ovpn",".rdp",
            // compactados, imagens de disco e backups
            ".zip",".7z",".rar",".tar",".gz",".tgz",".bz2",".xz",".zst",".bak",".backup",".bkp",".old",".vhdx",".vhd",".vmdk",".vdi",".qcow2",".iso",".img",".wim",".esd",
            // saves de jogos
            ".sav",".save",".sl2",
            // modelos de IA
            ".gguf",".safetensors",".ckpt",".pt",".pth",".onnx",
        };

        /// <summary>Nomes de pastas que, em qualquer parte do caminho, bloqueiam a operação.</summary>
        public static readonly HashSet<string> ProtectedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", ".svn", ".hg", ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".docker", ".claude", ".codex", ".gemini", ".cursor",
            "Saved Games", "My Games", "OneDrive", "Dropbox", "iCloudDrive", "DriveFS", "Google Drive", "Meu Drive", "My Drive",
            "Credentials", "Crypto", "Protect", "SystemCertificates", "Vault", "Wallet", "wallets", "keystore",
        };

        readonly List<string> _protectedRoots = new List<string>();
        readonly HashSet<string> _userExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _userDrives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> _userPaths = new List<string>();

        public ProtectionPolicy(IEnumerable<string> userPaths = null, IEnumerable<string> userExtensions = null, IEnumerable<string> userDrives = null)
        {
            void Add(string p) { if (!string.IsNullOrWhiteSpace(p)) _protectedRoots.Add(PathUtil.Normalize(p)); }
            Add(PathUtil.WindowsDir);
            Add(PathUtil.ProgramFiles);
            Add(PathUtil.ProgramFilesX86);
            Add(PathUtil.ProgramData);
            Add(Win32.KnownFolder(Win32.FOLDERID_Documents));
            Add(Win32.KnownFolder(Win32.FOLDERID_Pictures));
            Add(Win32.KnownFolder(Win32.FOLDERID_Videos));
            Add(Win32.KnownFolder(Win32.FOLDERID_Music));
            Add(Win32.KnownFolder(Win32.FOLDERID_Desktop));
            Add(Win32.KnownFolder(Win32.FOLDERID_Downloads));
            Add(Win32.KnownFolder(Win32.FOLDERID_SavedGames));
            Add(Environment.GetEnvironmentVariable("OneDrive"));
            Add(Environment.GetEnvironmentVariable("OneDriveCommercial"));
            Add(Path.Combine(PathUtil.LocalAppData, "Google", "DriveFS"));
            Add(Path.Combine(PathUtil.RoamingAppData, "Microsoft"));
            Add(AppPaths.Root);
            foreach (var p in userPaths ?? Enumerable.Empty<string>()) if (!string.IsNullOrWhiteSpace(p)) _userPaths.Add(PathUtil.Normalize(p));
            foreach (var e in userExtensions ?? Enumerable.Empty<string>()) if (!string.IsNullOrWhiteSpace(e)) _userExtensions.Add(e.StartsWith(".") ? e : "." + e);
            foreach (var d in userDrives ?? Enumerable.Empty<string>()) if (!string.IsNullOrWhiteSpace(d)) _userDrives.Add(d.Substring(0, Math.Min(2, d.Length)).ToUpperInvariant());
        }

        /// <summary>Permite que o autoteste proteja suas próprias pastas fictícias.</summary>
        public void AddProtectedRoot(string p) => _protectedRoots.Add(PathUtil.Normalize(p));

        /// <summary>
        /// Motivo pelo qual o caminho é protegido, ou null. <paramref name="ruleRoot"/> é a raiz da regra
        /// de limpeza: pastas protegidas que contêm a raiz (ex.: AppData\Roaming\Microsoft contendo uma regra
        /// explícita) só valem se a regra não for explicitamente documentada para aquele local.
        /// </summary>
        public string Check(string fullPath, string ruleRoot = null, IEnumerable<string> ruleAllowedNames = null)
        {
            var p = PathUtil.Normalize(fullPath);
            var name = Path.GetFileName(p);
            var ext = Path.GetExtension(name);
            bool allowedByRule = ruleAllowedNames != null && ruleAllowedNames.Any(pat => WildcardMatch(name, pat));

            foreach (var u in _userPaths) if (PathUtil.IsUnder(p, u)) return "Protegido pela sua lista permanente (" + u + ")";
            if (p.Length >= 2 && _userDrives.Contains(p.Substring(0, 2))) return "Unidade protegida pela sua lista permanente";
            if (!string.IsNullOrEmpty(ext) && _userExtensions.Contains(ext)) return "Extensão protegida pela sua lista permanente (" + ext + ")";
            if (!allowedByRule && !string.IsNullOrEmpty(ext) && ProtectedExtensions.Contains(ext)) return "Tipo de arquivo protegido (" + ext + "): documentos, mídia, código, bancos de dados, chaves e backups nunca são limpos";
            if (name.StartsWith("~", StringComparison.Ordinal)) return "Arquivo temporário do Office ou de editor (pode conter conteúdo não salvo)";

            var dir = Path.GetDirectoryName(p) ?? "";
            foreach (var seg in dir.Split('\\'))
                if (ProtectedFolderNames.Contains(seg)) return "Dentro de pasta protegida (" + seg + ")";

            foreach (var r in _protectedRoots)
            {
                if (!PathUtil.IsUnder(p, r)) continue;
                // A regra pode atuar dentro de uma pasta protegida só se a sua raiz estiver dentro dela
                // e não for a própria pasta protegida inteira (ex.: nunca "limpar AppData").
                if (ruleRoot != null && PathUtil.IsUnder(ruleRoot, r) && !PathUtil.Normalize(ruleRoot).Equals(r, StringComparison.OrdinalIgnoreCase)) continue;
                return "Dentro de local protegido (" + r + ")";
            }
            return null;
        }

        public static bool WildcardMatch(string text, string pattern)
        {
            var rx = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(text, rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        /// <summary>Pastas que nunca podem ser raiz de uma limpeza inteira.</summary>
        public static bool IsForbiddenRoot(string root)
        {
            var r = PathUtil.Normalize(root);
            var forbidden = new[]
            {
                Path.GetPathRoot(r), PathUtil.WindowsDir, PathUtil.ProgramFiles, PathUtil.ProgramFilesX86, PathUtil.ProgramData,
                PathUtil.LocalAppData, PathUtil.RoamingAppData, Path.Combine(PathUtil.UserProfile, "AppData"), PathUtil.UserProfile,
                Path.GetDirectoryName(PathUtil.UserProfile),
            };
            return forbidden.Any(f => f != null && PathUtil.Normalize(f).Equals(r, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Reconhece pelo conteúdo arquivos importantes com extensão enganosa (ex.: documento salvo como .tmp).</summary>
    public static class FileSignatures
    {
        static readonly (string name, int offset, byte[] magic)[] Known =
        {
            ("PDF", 0, B("%PDF")),
            ("ZIP/Office/OpenDocument", 0, new byte[] { 0x50, 0x4B, 0x03, 0x04 }),
            ("Office antigo (OLE)", 0, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }),
            ("JPEG", 0, new byte[] { 0xFF, 0xD8, 0xFF }),
            ("PNG", 0, new byte[] { 0x89, 0x50, 0x4E, 0x47 }),
            ("GIF", 0, B("GIF8")),
            ("WebP/AVI/WAV (RIFF)", 0, B("RIFF")),
            ("MP4/MOV/HEIC", 4, B("ftyp")),
            ("Matroska/WebM", 0, new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }),
            ("MP3", 0, B("ID3")),
            ("FLAC", 0, B("fLaC")),
            ("Ogg", 0, B("OggS")),
            ("SQLite", 0, B("SQLite format 3")),
            ("7-Zip", 0, new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }),
            ("RAR", 0, B("Rar!")),
            ("Photoshop", 0, B("8BPS")),
            ("TIFF", 0, new byte[] { 0x49, 0x49, 0x2A, 0x00 }),
            ("TIFF", 0, new byte[] { 0x4D, 0x4D, 0x00, 0x2A }),
            ("KeePass", 0, new byte[] { 0x03, 0xD9, 0xA2, 0x9A }),
            ("Chave/certificado PEM", 0, B("-----BEGIN")),
            ("RTF", 0, B("{\\rtf")),
            ("GZip", 0, new byte[] { 0x1F, 0x8B }),
            ("Disco virtual VHDX", 0, B("vhdxfile")),
            ("GGUF", 0, B("GGUF")),
        };

        static byte[] B(string s) => System.Text.Encoding.ASCII.GetBytes(s);

        /// <summary>Nome do formato importante detectado nos primeiros bytes, ou null.</summary>
        public static string Detect(byte[] head, int count)
        {
            foreach (var k in Known)
            {
                if (count < k.offset + k.magic.Length) continue;
                bool ok = true;
                for (int i = 0; i < k.magic.Length; i++) if (head[k.offset + i] != k.magic[i]) { ok = false; break; }
                if (ok) return k.name;
            }
            return null;
        }

        public static bool StartsWith(byte[] head, int count, int offset, byte[] magic)
        {
            if (count < offset + magic.Length) return false;
            for (int i = 0; i < magic.Length; i++) if (head[offset + i] != magic[i]) return false;
            return true;
        }
    }
}
