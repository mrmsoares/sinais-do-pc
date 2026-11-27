using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using SinaisDoPC.Core.Monitoring;

namespace SinaisDoPC.Core.Cloud
{
    public sealed class DriveStatus
    {
        public bool Installed;
        public string Version;
        public string ExePath;
        public bool Running;
        public string MountRoot;        // ex.: G:\
        public string MyDrivePath;      // ex.: G:\Meu Drive
        public string OtherComputersPath;
        public List<string> PossibleMirrorFolders = new List<string>();
        public string CachePath;
        public string CachePathSource;
        public long? CacheBytes;
        public int Accounts;
        public bool StreamingMode => MountRoot != null;
        public List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Integração com o Google Drive para computador (aplicativo oficial). Só usa mecanismos
    /// observáveis e suportados: programa instalado, processo, unidade montada, pastas e as chaves de
    /// configuração documentadas para administradores. Não lê os bancos de dados internos do aplicativo.
    /// </summary>
    public static class GoogleDrive
    {
        public static DriveStatus Detect(bool measureCache = false)
        {
            var s = new DriveStatus();
            // Programa instalado (registro Uninstall, somente leitura).
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    try
                    {
                        using (var k = hive.OpenSubKey(path))
                        {
                            if (k == null) continue;
                            foreach (var n in k.GetSubKeyNames())
                                using (var e = k.OpenSubKey(n))
                                {
                                    var dn = e?.GetValue("DisplayName") as string;
                                    if (dn != null && dn.Equals("Google Drive", StringComparison.OrdinalIgnoreCase))
                                    {
                                        s.Installed = true;
                                        s.Version = e.GetValue("DisplayVersion") as string;
                                    }
                                }
                        }
                    }
                    catch { }
                }
            var baseDir = Path.Combine(PathUtil.ProgramFiles, "Google", "Drive File Stream");
            if (Directory.Exists(baseDir))
            {
                s.Installed = true;
                var exe = Directory.GetDirectories(baseDir).Select(d => Path.Combine(d, "GoogleDriveFS.exe")).Where(File.Exists).OrderByDescending(f => f).FirstOrDefault();
                if (exe != null) { s.ExePath = exe; if (s.Version == null) s.Version = Path.GetFileName(Path.GetDirectoryName(exe)); }
            }
            var ps = Process.GetProcessesByName("GoogleDriveFS");
            s.Running = ps.Length > 0;
            foreach (var p in ps) p.Dispose();

            // Unidade virtual (modo streaming).
            foreach (var v in VolumeInfo.LocalVolumes().Where(v => v.IsCloudVirtual))
            {
                s.MountRoot = v.Root;
                foreach (var name in new[] { "Meu Drive", "My Drive", "Mi unidad" })
                    if (Directory.Exists(Path.Combine(v.Root, name))) { s.MyDrivePath = Path.Combine(v.Root, name); break; }
                foreach (var name in new[] { "Outros computadores", "Other computers" })
                    if (Directory.Exists(Path.Combine(v.Root, name))) { s.OtherComputersPath = Path.Combine(v.Root, name); break; }
            }
            // Possíveis pastas espelhadas (modo espelhamento): nome padrão dentro do perfil do usuário.
            foreach (var name in new[] { "My Drive", "Meu Drive", "Google Drive" })
            {
                var p = Path.Combine(PathUtil.UserProfile, name);
                if (Directory.Exists(p)) s.PossibleMirrorFolders.Add(p);
            }

            // Cache: caminho padrão ou o configurado pela chave ContentCachePath (configuração de administrador).
            string custom = null;
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try { using (var k = hive.OpenSubKey(@"Software\Google\DriveFS")) { var v = k?.GetValue("ContentCachePath") as string; if (!string.IsNullOrEmpty(v)) { custom = v; break; } } }
                catch { }
            }
            s.CachePath = custom ?? Path.Combine(PathUtil.LocalAppData, "Google", "DriveFS");
            s.CachePathSource = custom != null ? "Configuração ContentCachePath do Google Drive" : "Local padrão do Google Drive para computador";
            if (Directory.Exists(s.CachePath))
            {
                try { s.Accounts = Directory.GetDirectories(s.CachePath).Count(d => Path.GetFileName(d).All(char.IsDigit)); } catch { }
                if (measureCache)
                {
                    try
                    {
                        var r = new Storage.VolumeScanner(new Storage.ScanOptions { Background = true, Workers = 2 }).Scan(s.CachePath);
                        s.CacheBytes = r.Root.Alloc;
                    }
                    catch (Exception ex) { s.Notes.Add("Não foi possível medir o cache: " + ex.Message); }
                }
            }
            if (s.MountRoot != null) s.Notes.Add("No modo streaming, o Windows informa para " + s.MountRoot.TrimEnd('\\') + " o espaço do disco local onde fica o cache, não a cota da sua conta Google. A cota real só aparece conectando a API do Google Drive (opcional).");
            if (s.Installed && !s.Running) s.Notes.Add("O Google Drive para computador está instalado, mas não está em execução: nada está sendo sincronizado agora.");
            return s;
        }

        public static bool IsGoogleDriveMount(string root)
        {
            try { return VolumeInfo.LocalVolumes().Any(v => v.IsCloudVirtual && v.Root.Equals(root, StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }

        /// <summary>
        /// Cria a estrutura de categorias dentro do Meu Drive. Só cria pastas que não existem; nunca
        /// renomeia, move nem apaga nada. Devolve o que foi criado e o que já existia.
        /// </summary>
        public static List<string> CreateStructure(string myDrive, string rootName, IEnumerable<string> categories)
        {
            var log = new List<string>();
            if (string.IsNullOrWhiteSpace(myDrive) || !Directory.Exists(myDrive)) throw new DirectoryNotFoundException("Meu Drive não encontrado. Abra o Google Drive para computador.");
            var bad = Path.GetInvalidFileNameChars();
            if (string.IsNullOrWhiteSpace(rootName) || rootName.IndexOfAny(bad) >= 0) throw new ArgumentException("Nome de pasta inválido: " + rootName);
            var root = Path.Combine(myDrive, rootName.Trim());
            if (!Directory.Exists(root)) { Directory.CreateDirectory(root); log.Add("Criada: " + root); } else log.Add("Já existia: " + root);
            foreach (var c in categories.Where(c => !string.IsNullOrWhiteSpace(c)))
            {
                if (c.IndexOfAny(bad) >= 0) { log.Add("Ignorada (nome inválido): " + c); continue; }
                var p = Path.Combine(root, c.Trim());
                if (!Directory.Exists(p)) { Directory.CreateDirectory(p); log.Add("Criada: " + p); } else log.Add("Já existia: " + p);
            }
            return log;
        }
    }
}
