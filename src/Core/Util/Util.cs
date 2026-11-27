using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core
{
    /// <summary>Locais de dados do próprio aplicativo (todos dentro de %LOCALAPPDATA%\SinaisDoPC).</summary>
    public static class AppPaths
    {
        static string _root;
        /// <summary>Permite que os testes usem um diretório isolado.</summary>
        public static void OverrideRoot(string root) { _root = root; }

        public static string Root
        {
            get
            {
                var r = _root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SinaisDoPC");
                Directory.CreateDirectory(r);
                return r;
            }
        }
        public static string Sub(string name) { var p = Path.Combine(Root, name); Directory.CreateDirectory(p); return p; }
        public static string SettingsFile => Path.Combine(Root, "configuracoes.json");
        public static string SecretsFile => Path.Combine(Root, "segredos.dat");
        public static string LogDir => Sub("logs");
        public static string HistoryDir => Sub("historico");
        public static string AuditDir => Sub("auditoria");
        public static string SnapshotsDir => Sub("instantaneos");
        public static string MigrationDir => Sub("migracoes");
        public static string SelfTestFile => Path.Combine(Root, "autoteste.json");
    }

    /// <summary>Registro de diagnóstico do próprio aplicativo, com tamanho limitado (2 arquivos de 1 MB).</summary>
    public static class AppLog
    {
        static readonly object _lock = new object();
        const long MaxBytes = 1024 * 1024;

        public static void Info(string area, string msg) => Write("INFO", area, msg);
        public static void Warn(string area, string msg) => Write("AVISO", area, msg);
        public static void Error(string area, Exception ex) => Write("ERRO", area, ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
        public static void Error(string area, string msg) => Write("ERRO", area, msg);

        static void Write(string level, string area, string msg)
        {
            try
            {
                lock (_lock)
                {
                    var file = Path.Combine(AppPaths.LogDir, "sinais.log");
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        var old = file + ".1";
                        if (File.Exists(old)) File.Delete(old); // registro do próprio app, não do usuário
                        File.Move(file, old);
                    }
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + area + ": " + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    /// <summary>Formatação em português do Brasil.</summary>
    public static class Fmt
    {
        public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

        public static string Bytes(double b, int decimals = 1)
        {
            if (double.IsNaN(b)) return "—";
            string sign = b < 0 ? "−" : "";
            b = Math.Abs(b);
            string[] u = { "B", "KB", "MB", "GB", "TB", "PB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            int d = i == 0 ? 0 : (b >= 100 ? 0 : decimals);
            return sign + b.ToString("N" + d, PtBr) + " " + u[i];
        }

        public static string Bytes(ulong b) => Bytes((double)b);
        public static string Bytes(long b) => Bytes((double)b);
        public static string Rate(double bps) => Bytes(bps) + "/s";
        public static string Pct(double v, int d = 0) => v.ToString("N" + d, PtBr) + "%";
        public static string Num(double v, int d = 0) => v.ToString("N" + d, PtBr);
        public static string Gb(ulong b) => (b / 1073741824.0).ToString("N1", PtBr);

        public static string Duration(TimeSpan t)
        {
            if (t.TotalDays >= 1) return string.Format(PtBr, "{0} d {1} h {2:00} min", (int)t.TotalDays, t.Hours, t.Minutes);
            if (t.TotalHours >= 1) return string.Format(PtBr, "{0} h {1:00} min", (int)t.TotalHours, t.Minutes);
            if (t.TotalMinutes >= 1) return string.Format(PtBr, "{0} min {1:00} s", (int)t.TotalMinutes, t.Seconds);
            return string.Format(PtBr, "{0:N1} s", t.TotalSeconds);
        }

        public static string Date(DateTime d) => d == DateTime.MinValue ? "—" : d.ToString("dd/MM/yyyy HH:mm", PtBr);
        public static string DateShort(DateTime d) => d == DateTime.MinValue ? "—" : d.ToString("dd/MM/yyyy", PtBr);

        public static string Plural(long n, string um, string varios) => Num(n) + " " + (n == 1 ? um : varios);
    }

    /// <summary>Operações de caminho seguras (comparação sem diferenciar maiúsculas, prefixo de pasta).</summary>
    public static class PathUtil
    {
        public static string Normalize(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return p;
            p = Win32.StripLongPath(p.Trim()).Replace('/', '\\');
            try { p = Path.GetFullPath(p); } catch { }
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }

        /// <summary>Verdadeiro se <paramref name="path"/> é a própria pasta ou está dentro dela.</summary>
        public static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            path = Normalize(path); folder = Normalize(folder);
            if (path.Equals(folder, StringComparison.OrdinalIgnoreCase)) return true;
            var f = folder.EndsWith("\\") ? folder : folder + "\\";
            return path.StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        public static string Ext(string name)
        {
            int i = name.LastIndexOf('.');
            if (i <= 0 || i == name.Length - 1) return "(sem extensão)";
            var e = name.Substring(i).ToLowerInvariant();
            return e.Length > 16 ? "(sem extensão)" : e;
        }

        public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static string RoamingAppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static string WindowsDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        public static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        public static string Temp => RealPath(Path.GetTempPath()) ?? Normalize(Path.GetTempPath());

        /// <summary>
        /// Caminho real de uma pasta existente, com nomes longos e junctions resolvidas
        /// (ex.: o nome curto C:\Users\FULANO~1 vira C:\Users\Fulano de Tal). Null se não existir.
        /// </summary>
        public static string RealPath(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            using (var h = Win32.CreateFile(Win32.LongPath(Normalize(dir)), Win32.FILE_READ_ATTRIBUTES,
                Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE | Win32.FILE_SHARE_DELETE, IntPtr.Zero, Win32.OPEN_EXISTING,
                Win32.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var sb = new StringBuilder(1024);
                uint n = Win32.GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n >= sb.Capacity) return null;
                return Normalize(Win32.StripLongPath(sb.ToString()));
            }
        }

        /// <summary>Verdadeiro se a própria pasta for um ponto de nova análise (junction, link simbólico).</summary>
        public static bool IsReparse(string path)
        {
            uint a = Win32.GetFileAttributes(Win32.LongPath(path));
            return a != Win32.INVALID_FILE_ATTRIBUTES && (a & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0;
        }

        /// <summary>
        /// Substitui partes que identificam o usuário (nome da conta, pastas pessoais) por marcadores,
        /// para uso no assistente de IA quando o envio de caminhos completos não foi autorizado.
        /// </summary>
        public static string Anonymize(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            var pairs = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(LocalAppData, "%LOCALAPPDATA%"),
                new KeyValuePair<string, string>(RoamingAppData, "%APPDATA%"),
                new KeyValuePair<string, string>(UserProfile, "%USERPROFILE%"),
            };
            foreach (var kv in pairs)
                if (!string.IsNullOrEmpty(kv.Key) && IsUnder(p, kv.Key))
                    return kv.Value + p.Substring(Normalize(kv.Key).Length);
            var user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && user.Length > 2)
                p = p.Replace(user, "<usuário>");
            return p;
        }
    }

    public static class Hashing
    {
        public static string Sha256File(string path, System.Threading.CancellationToken ct = default)
        {
            using (var fs = new FileStream(Win32.LongPath(path), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                return Sha256Stream(fs, ct);
        }

        public static string Sha256Stream(Stream s, System.Threading.CancellationToken ct = default)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var buf = new byte[1 << 16];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return ToHex(sha.Hash);
            }
        }

        public static string ToHex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }
}
