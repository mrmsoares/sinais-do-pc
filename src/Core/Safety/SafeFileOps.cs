using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Safety
{
    /// <summary>Identidade de um arquivo no momento da análise.</summary>
    public sealed class FileIdentity
    {
        public string Path;
        public uint VolumeSerial;
        public ulong FileIndex;
        public long Size;
        public long LastWrite;   // FILETIME
        public long Created;
        public long LastAccess;
        public long AllocSize;
        public uint Attributes;
        public uint Links;
    }

    public enum OpOutcome { Done, Skipped, Failed }

    public sealed class OpResult
    {
        public OpOutcome Outcome;
        public string Reason;
        public long FreedBytes;      // espaço efetivamente liberado no volume de origem
        public string QuarantinePath;
        public string Sha256;
        public static OpResult Skip(string r) => new OpResult { Outcome = OpOutcome.Skipped, Reason = r };
        public static OpResult Fail(string r) => new OpResult { Outcome = OpOutcome.Failed, Reason = r };
    }

    /// <summary>
    /// A única classe do aplicativo que remove ou move arquivos. Cada operação:
    /// 1) abre o arquivo com acesso exclusivo (se outro programa o usa, ele é ignorado);
    /// 2) revalida no identificador aberto: mesmo arquivo (volume e índice), mesmo tamanho e data,
    ///    sem atributos de reparse/oculto/sistema/somente leitura, um único nome (sem hard links),
    ///    caminho final real igual ao analisado (impede junctions e links simbólicos no caminho),
    ///    política de proteção e assinatura de conteúdo;
    /// 3) só então marca o arquivo para exclusão no próprio identificador (sem janela de troca).
    /// Nunca força exclusão, nunca altera permissões, nunca apaga pastas inteiras.
    /// </summary>
    public static class SafeFileOps
    {
        public const int HeadBytes = 64;

        /// <summary>Lê a identidade sem abrir conteúdo (somente atributos).</summary>
        public static FileIdentity Identify(string path)
        {
            using (var h = Win32.CreateFile(Win32.LongPath(path), Win32.FILE_READ_ATTRIBUTES, Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE | Win32.FILE_SHARE_DELETE,
                IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OPEN_REPARSE_POINT | Win32.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                return Read(h, path);
            }
        }

        static FileIdentity Read(SafeFileHandle h, string path)
        {
            Win32.BY_HANDLE_FILE_INFORMATION bi;
            if (!Win32.GetFileInformationByHandle(h, out bi)) return null;
            var id = new FileIdentity
            {
                Path = path,
                VolumeSerial = bi.VolumeSerialNumber,
                FileIndex = ((ulong)bi.FileIndexHigh << 32) | bi.FileIndexLow,
                Size = ((long)bi.FileSizeHigh << 32) | bi.FileSizeLow,
                LastWrite = bi.LastWriteTime,
                Created = bi.CreationTime,
                LastAccess = bi.LastAccessTime,
                Attributes = bi.FileAttributes,
                Links = bi.NumberOfLinks,
            };
            Win32.FILE_STANDARD_INFO si;
            if (Win32.GetFileStandardInfo(h, Win32.FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo, out si, (uint)Marshal.SizeOf(typeof(Win32.FILE_STANDARD_INFO))))
                id.AllocSize = si.AllocationSize;
            return id;
        }

        static string FinalPath(SafeFileHandle h)
        {
            var sb = new StringBuilder(1024);
            uint n = Win32.GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0);
            if (n == 0 || n >= sb.Capacity) return null;
            return Win32.StripLongPath(sb.ToString());
        }

        /// <summary>Verificações comuns sobre um identificador aberto com acesso exclusivo.</summary>
        static string Validate(SafeFileHandle h, FileIdentity expected, string ruleRoot, ProtectionPolicy policy, CleanupRule rule, out FileIdentity now, out byte[] head, out int headLen)
        {
            head = new byte[HeadBytes]; headLen = 0;
            now = Read(h, expected.Path);
            if (now == null) return "Não foi possível ler os atributos do arquivo";
            if (now.VolumeSerial != expected.VolumeSerial || now.FileIndex != expected.FileIndex) return "Não é mais o mesmo arquivo da análise (foi substituído)";
            if (now.Size != expected.Size || now.LastWrite != expected.LastWrite) return "O arquivo foi modificado depois da análise";
            if ((now.Attributes & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return "É um link ou ponto de nova análise";
            if ((now.Attributes & Win32.FILE_ATTRIBUTE_DIRECTORY) != 0) return "É uma pasta (pastas nunca são apagadas inteiras)";
            if ((now.Attributes & (Win32.FILE_ATTRIBUTE_OFFLINE | Win32.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32.FILE_ATTRIBUTE_RECALL_ON_OPEN)) != 0) return "Arquivo de nuvem (não é limpo pelo Sinais do PC)";
            if (rule?.SkipHiddenSystemReadOnly != false && (now.Attributes & (Win32.FILE_ATTRIBUTE_HIDDEN | Win32.FILE_ATTRIBUTE_SYSTEM | Win32.FILE_ATTRIBUTE_READONLY)) != 0) return "Arquivo oculto, de sistema ou somente leitura";
            if (now.Links != 1) return "O arquivo tem " + now.Links + " nomes (hard links); apagar um deles não libera espaço";

            var final = FinalPath(h);
            if (final == null) return "Não foi possível confirmar o caminho real do arquivo";
            if (!PathUtil.Normalize(final).Equals(PathUtil.Normalize(expected.Path), StringComparison.OrdinalIgnoreCase))
                return "O caminho real difere do analisado (junction ou link no caminho): " + final;
            if (ruleRoot != null && !PathUtil.IsUnder(final, ruleRoot)) return "Fora da pasta da regra";

            var prot = policy.Check(final, ruleRoot, rule?.AllowedProtectedNames);
            if (prot != null) return prot;

            if (rule != null)
            {
                // Último acesso: vale o registrado ANTES da leitura de 64 bytes feita pela própria análise.
                var age = DateTime.Now - DateTime.FromFileTime(Math.Max(now.LastWrite, Math.Max(now.Created, expected.LastAccess)));
                if (age < rule.MinAge) return "Usado recentemente (" + Fmt.Duration(age) + ")";
                if (rule.AllowedNames != null && !rule.AllowedNames.IsMatch(System.IO.Path.GetFileName(final))) return "Nome fora do padrão documentado da regra";
            }

            // Assinatura do conteúdo: lê só os primeiros bytes do próprio identificador aberto.
            try
            {
                using (var fs = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read, 4096, false))
                {
                    headLen = fs.Read(head, 0, head.Length);
                }
            }
            catch (Exception ex) { return "Não foi possível ler o início do arquivo: " + ex.Message; }
            if (rule != null && rule.BlockImportantSignatures)
            {
                var sig = FileSignatures.Detect(head, headLen);
                if (sig != null) return "O conteúdo parece ser um arquivo importante (" + sig + "), apesar do nome";
            }
            if (rule?.ContentCheck != null && !rule.ContentCheck(System.IO.Path.GetFileName(final), head, headLen))
                return "Conteúdo sem a " + (rule.ContentCheckDescription ?? "assinatura esperada");
            return null;
        }

        static SafeFileHandle OpenExclusive(string path, out string why)
        {
            why = null;
            var h = Win32.CreateFile(Win32.LongPath(path), Win32.DELETE | Win32.GENERIC_READ | Win32.FILE_READ_ATTRIBUTES | Win32.SYNCHRONIZE,
                Win32.FILE_SHARE_NONE, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OPEN_REPARSE_POINT | Win32.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            int err = Marshal.GetLastWin32Error();
            h.Dispose();
            why = err == Win32.ERROR_SHARING_VIOLATION || err == Win32.ERROR_LOCK_VIOLATION ? "Em uso por outro programa (não é forçado)"
                : err == Win32.ERROR_ACCESS_DENIED ? "Sem permissão (o Sinais do PC não altera permissões)"
                : err == Win32.ERROR_FILE_NOT_FOUND || err == Win32.ERROR_PATH_NOT_FOUND ? "O arquivo não existe mais"
                : "Não foi possível abrir (código " + err + ")";
            return null;
        }

        /// <summary>Exclusão permanente validada. Só para itens de regras verdes autorizados pelo usuário.</summary>
        public static OpResult DeleteValidated(FileIdentity expected, string ruleRoot, ProtectionPolicy policy, CleanupRule rule)
        {
            if (!SafetyGate.Allows(expected.Path)) return OpResult.Skip("Operações destrutivas bloqueadas: o autoteste de segurança ainda não foi aprovado nesta versão");
            string why;
            using (var h = OpenExclusive(expected.Path, out why))
            {
                if (h == null) return OpResult.Skip(why);
                FileIdentity now; byte[] head; int n;
                var v = Validate(h, expected, ruleRoot, policy, rule, out now, out head, out n);
                if (v != null) return OpResult.Skip(v);
                var disp = new Win32.FILE_DISPOSITION_INFO { DeleteFile = true };
                if (!Win32.SetFileDisposition(h, Win32.FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, ref disp, (uint)Marshal.SizeOf(typeof(Win32.FILE_DISPOSITION_INFO))))
                    return OpResult.Fail("O Windows recusou a exclusão (código " + Marshal.GetLastWin32Error() + ")");
                expected.AllocSize = now.AllocSize;
            }
            // Confirma que o arquivo deixou de existir.
            if (Win32.GetFileAttributes(Win32.LongPath(expected.Path)) != Win32.INVALID_FILE_ATTRIBUTES)
                return OpResult.Fail("O arquivo continua existindo após a exclusão");
            return new OpResult { Outcome = OpOutcome.Done, FreedBytes = expected.AllocSize, Reason = "Excluído permanentemente" };
        }

        /// <summary>
        /// Quarentena em OUTRO volume: copia, confere o hash SHA-256 da cópia, registra o manifesto e só
        /// então remove o original. Se qualquer passo falhar, o original fica intacto.
        /// </summary>
        public static OpResult QuarantineValidated(FileIdentity expected, string ruleRoot, ProtectionPolicy policy, CleanupRule rule, string quarantineDir, Action<string, string, string> writeManifest)
        {
            if (!SafetyGate.Allows(expected.Path)) return OpResult.Skip("Operações destrutivas bloqueadas: o autoteste de segurança ainda não foi aprovado nesta versão");
            if (string.Equals(System.IO.Path.GetPathRoot(quarantineDir), System.IO.Path.GetPathRoot(expected.Path), StringComparison.OrdinalIgnoreCase))
                return OpResult.Skip("A quarentena precisa ficar em outro volume (no mesmo disco não libera espaço)");
            string why;
            using (var h = OpenExclusive(expected.Path, out why))
            {
                if (h == null) return OpResult.Skip(why);
                FileIdentity now; byte[] head; int n;
                var v = Validate(h, expected, ruleRoot, policy, rule, out now, out head, out n);
                if (v != null) return OpResult.Skip(v);

                var rel = expected.Path.Replace(":", "").TrimStart('\\');
                var dest = System.IO.Path.Combine(quarantineDir, rel);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                string srcHash, dstHash;
                try
                {
                    using (var src = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read, 1 << 16, false))
                    using (var dst = new FileStream(Win32.LongPath(dest), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        src.Position = 0;
                        var buf = new byte[1 << 16];
                        int r;
                        while ((r = src.Read(buf, 0, buf.Length)) > 0) { sha.TransformBlock(buf, 0, r, null, 0); dst.Write(buf, 0, r); }
                        sha.TransformFinalBlock(buf, 0, 0);
                        srcHash = Hashing.ToHex(sha.Hash);
                        dst.Flush(true);
                    }
                    dstHash = Hashing.Sha256File(dest);
                }
                catch (Exception ex)
                {
                    TryRemoveOwnCopy(dest);
                    return OpResult.Fail("Falha ao copiar para a quarentena: " + ex.Message + ". O original foi preservado.");
                }
                if (srcHash != dstHash)
                {
                    TryRemoveOwnCopy(dest);
                    return OpResult.Fail("A cópia na quarentena não confere com o original (hash diferente). O original foi preservado.");
                }
                try { writeManifest(expected.Path, dest, srcHash); }
                catch (Exception ex)
                {
                    TryRemoveOwnCopy(dest);
                    return OpResult.Fail("Não foi possível registrar o manifesto de restauração: " + ex.Message + ". O original foi preservado.");
                }
                var disp = new Win32.FILE_DISPOSITION_INFO { DeleteFile = true };
                if (!Win32.SetFileDisposition(h, Win32.FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, ref disp, (uint)Marshal.SizeOf(typeof(Win32.FILE_DISPOSITION_INFO))))
                    return OpResult.Fail("A cópia está na quarentena, mas o Windows recusou remover o original (código " + Marshal.GetLastWin32Error() + "). Nada foi perdido.");
                expected.AllocSize = now.AllocSize;
                return new OpResult { Outcome = OpOutcome.Done, FreedBytes = now.AllocSize, QuarantinePath = dest, Sha256 = srcHash, Reason = "Movido para a quarentena e conferido por SHA-256" };
            }
        }

        /// <summary>Remove apenas uma cópia que o próprio aplicativo acabou de criar na quarentena.</summary>
        static void TryRemoveOwnCopy(string dest)
        {
            try { if (File.Exists(dest)) File.Delete(dest); } catch { }
        }

        /// <summary>Restaura da quarentena sem sobrescrever nada e confere o hash.</summary>
        public static OpResult Restore(string quarantinePath, string originalPath, string expectedSha256)
        {
            if (!File.Exists(quarantinePath)) return OpResult.Fail("A cópia na quarentena não existe mais");
            if (File.Exists(originalPath) || Directory.Exists(originalPath)) return OpResult.Skip("Já existe um item no caminho original; nada foi sobrescrito");
            var h = Hashing.Sha256File(quarantinePath);
            if (!string.Equals(h, expectedSha256, StringComparison.OrdinalIgnoreCase)) return OpResult.Fail("A cópia na quarentena não confere com o hash registrado; restauração cancelada");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(originalPath));
            using (var src = new FileStream(Win32.LongPath(quarantinePath), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var dst = new FileStream(Win32.LongPath(originalPath), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
            {
                src.CopyTo(dst);
                dst.Flush(true);
            }
            var back = Hashing.Sha256File(originalPath);
            if (!string.Equals(back, expectedSha256, StringComparison.OrdinalIgnoreCase)) return OpResult.Fail("O arquivo restaurado não confere com o original; a cópia da quarentena foi mantida");
            return new OpResult { Outcome = OpOutcome.Done, Reason = "Restaurado e conferido por SHA-256 (a cópia da quarentena foi mantida até você descartá-la)" };
        }

        // ---------------- Lixeira ----------------
        //
        // A Lixeira só é acessível pelo caminho (SHFileOperation). Para que o objeto reciclado seja exatamente
        // o validado, durante toda a operação: (1) cada pasta do caminho fica aberta sem compartilhar exclusão,
        // o que impede renomeá-la ou trocá-la por uma junction; (2) o próprio arquivo fica aberto (lendo e
        // compartilhando só leitura e exclusão), o que impede gravações; (3) depois, o caminho real desse mesmo
        // identificador precisa estar dentro de \$Recycle.Bin\. Se o Windows tentar excluir em vez de reciclar,
        // a exclusão é desfeita no identificador e o arquivo fica preservado.

        /// <summary>Mantém abertas, sem compartilhar exclusão, todas as pastas acima do arquivo.</summary>
        public sealed class AncestorPins : IDisposable
        {
            readonly List<SafeFileHandle> _h = new List<SafeFileHandle>();
            internal void Add(SafeFileHandle h) => _h.Add(h);
            public int Count => _h.Count;
            public void Dispose() { foreach (var h in _h) h.Dispose(); _h.Clear(); }
        }

        public static AncestorPins PinAncestors(string filePath, out string why)
        {
            why = null;
            var pins = new AncestorPins();
            var dirs = new List<string>();
            for (var d = System.IO.Path.GetDirectoryName(PathUtil.Normalize(filePath)); !string.IsNullOrEmpty(d); d = System.IO.Path.GetDirectoryName(d)) dirs.Add(d);
            dirs.Reverse(); // da raiz do volume até a pasta do arquivo
            foreach (var d in dirs)
            {
                var p = d.EndsWith("\\") ? d : d + "\\";
                var h = Win32.CreateFile(Win32.LongPath(p), Win32.FILE_LIST_DIRECTORY | Win32.FILE_READ_ATTRIBUTES | Win32.SYNCHRONIZE,
                    Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING,
                    Win32.FILE_FLAG_BACKUP_SEMANTICS | Win32.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
                if (h.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    h.Dispose(); pins.Dispose();
                    why = "Não foi possível travar a pasta " + d + " durante a operação (código " + err + "); nada foi feito";
                    return null;
                }
                pins.Add(h);
                Win32.BY_HANDLE_FILE_INFORMATION bi;
                if (d.Length > 3 && (!Win32.GetFileInformationByHandle(h, out bi) || (bi.FileAttributes & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0))
                {
                    pins.Dispose();
                    why = "Há um link ou junction no caminho (" + d + "); nada foi feito";
                    return null;
                }
            }
            return pins;
        }

        /// <summary>Abre para validar e reciclar: lê e exige exclusão; só permite outros leitores e a própria exclusão.</summary>
        static SafeFileHandle OpenForRecycle(string path, out string why)
        {
            why = null;
            var h = Win32.CreateFile(Win32.LongPath(path), Win32.DELETE | Win32.GENERIC_READ | Win32.FILE_READ_ATTRIBUTES | Win32.SYNCHRONIZE,
                Win32.FILE_SHARE_READ | Win32.FILE_SHARE_DELETE, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OPEN_REPARSE_POINT | Win32.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            int err = Marshal.GetLastWin32Error();
            h.Dispose();
            why = err == Win32.ERROR_SHARING_VIOLATION || err == Win32.ERROR_LOCK_VIOLATION ? "Em uso por outro programa (não é forçado)"
                : err == Win32.ERROR_ACCESS_DENIED ? "Sem permissão (o Sinais do PC não altera permissões)"
                : err == Win32.ERROR_FILE_NOT_FOUND || err == Win32.ERROR_PATH_NOT_FOUND ? "O arquivo não existe mais"
                : "Não foi possível abrir (código " + err + ")";
            return null;
        }

        /// <summary>
        /// Original de uma migração: só vai para a Lixeira se continuar idêntico (tamanho, data e SHA-256 do
        /// conteúdo inteiro, relido agora) ao que foi conferido na nuvem e no backup.
        /// </summary>
        public static OpResult RecycleMigratedOriginal(string path, long size, long lastWrite, string sha256)
        {
            if (!SafetyGate.Allows(path)) return OpResult.Skip("Operações destrutivas bloqueadas: o autoteste de segurança ainda não foi aprovado nesta versão");
            string why;
            using (var pins = PinAncestors(path, out why))
            {
                if (pins == null) return OpResult.Skip(why);
                using (var h = OpenForRecycle(path, out why))
                {
                    if (h == null) return OpResult.Skip(why);
                    var now = Read(h, path);
                    if (now == null) return OpResult.Skip("Não foi possível ler os atributos");
                    if (now.Size != size || now.LastWrite != lastWrite) return OpResult.Skip("O original mudou depois da conferência");
                    if ((now.Attributes & Win32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 || now.Links != 1) return OpResult.Skip("Link ou arquivo com vários nomes");
                    var final = FinalPath(h);
                    if (final == null || !PathUtil.Normalize(final).Equals(PathUtil.Normalize(path), StringComparison.OrdinalIgnoreCase)) return OpResult.Skip("O caminho real difere do conferido");
                    string actual;
                    using (var fs = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read, 1 << 16, false)) actual = Hashing.Sha256Stream(fs);
                    if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase)) return OpResult.Skip("O conteúdo do original não confere com o conferido na nuvem");
                    var r = RecycleHeld(h, path);
                    if (r.Outcome == OpOutcome.Done) r.Reason = "Original na Lixeira (restaurável). O espaço só é liberado quando você esvaziar a Lixeira.";
                    return r;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        const uint FO_DELETE = 3;
        // Sem FOF_SILENT nem FOF_NOERRORUI: avisos e erros do Windows (inclusive o de exclusão sem Lixeira) ficam visíveis.
        const ushort FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_WANTNUKEWARNING = 0x4000;

        /// <summary>Recicla o arquivo cujo identificador validado está aberto e confirma o resultado nesse mesmo identificador.</summary>
        static OpResult RecycleHeld(SafeFileHandle h, string path)
        {
            int code = -1; bool aborted = false;
            var t = new System.Threading.Thread(() =>
            {
                var op = new SHFILEOPSTRUCT { wFunc = FO_DELETE, pFrom = path + "\0\0", fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING) };
                code = SHFileOperation(ref op);
                aborted = op.fAnyOperationsAborted;
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA); // funções do Shell esperam uma thread STA
            t.Start(); t.Join();

            var final = FinalPath(h);
            if (final != null && final.IndexOf("\\$Recycle.Bin\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return new OpResult { Outcome = OpOutcome.Done, FreedBytes = 0, Reason = "Movido para a Lixeira (reversível; o espaço só é liberado ao esvaziá-la)" };
            Win32.FILE_STANDARD_INFO si;
            if (Win32.GetFileStandardInfo(h, Win32.FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo, out si, (uint)Marshal.SizeOf(typeof(Win32.FILE_STANDARD_INFO))) && si.DeletePending)
            {
                var undo = new Win32.FILE_DISPOSITION_INFO { DeleteFile = false };
                bool ok = Win32.SetFileDisposition(h, Win32.FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, ref undo, (uint)Marshal.SizeOf(typeof(Win32.FILE_DISPOSITION_INFO)));
                return OpResult.Fail(ok ? "O Windows tentou excluir o arquivo sem usar a Lixeira; a exclusão foi desfeita e o arquivo foi preservado"
                                        : "O Windows marcou o arquivo para exclusão sem usar a Lixeira e não foi possível desfazer (código " + Marshal.GetLastWin32Error() + ")");
            }
            if (code != 0 || aborted) return OpResult.Fail("O Windows não moveu o arquivo para a Lixeira (código " + code + "); o arquivo continua no lugar");
            return OpResult.Fail("Não foi possível confirmar que o arquivo validado está na Lixeira; ele continua em " + (final ?? "local desconhecido"));
        }

        /// <summary>
        /// Move para a Lixeira (reversível). Não libera espaço até a Lixeira ser esvaziada, então o
        /// espaço liberado informado é zero.
        /// </summary>
        public static OpResult RecycleValidated(FileIdentity expected, string ruleRoot, ProtectionPolicy policy, CleanupRule rule)
        {
            if (!SafetyGate.Allows(expected.Path)) return OpResult.Skip("Operações destrutivas bloqueadas: o autoteste de segurança ainda não foi aprovado nesta versão");
            string why;
            using (var pins = PinAncestors(expected.Path, out why))
            {
                if (pins == null) return OpResult.Skip(why);
                using (var h = OpenForRecycle(expected.Path, out why))
                {
                    if (h == null) return OpResult.Skip(why);
                    FileIdentity now; byte[] head; int n;
                    var v = Validate(h, expected, ruleRoot, policy, rule, out now, out head, out n);
                    if (v != null) return OpResult.Skip(v);
                    return RecycleHeld(h, expected.Path);
                }
            }
        }
    }
}