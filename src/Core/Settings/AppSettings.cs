using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SinaisDoPC.Core.Settings
{
    /// <summary>Configurações do usuário (arquivo JSON em %LOCALAPPDATA%\SinaisDoPC).</summary>
    public sealed class AppSettings
    {
        // Alertas
        public double MemoryAlertPct = 90;
        public int MemoryAlertSeconds = 30;
        public double DiskFreeAlertPct = 10;
        public double DiskFreeAlertGb = 20;
        public double EmergencyFreeGb = 5;
        public double GrowthAlertGbPerHour = 5;
        public double ProcessCpuAlertPct = 90;
        public int ProcessCpuAlertSeconds = 120;
        public int AlertCooldownMinutes = 10;
        public bool NotificationsEnabled = true;

        // Histórico
        public int HistoryRetentionDays = 90;
        public int HistoryMaxMb = 50;
        public int SnapshotIntervalHours = 24;
        public bool TrackFileChanges = true;

        // Varredura
        public bool ScanBackgroundMode = true;
        public int ScanWorkers = 3;

        // Proteção permanente definida pelo usuário
        public List<string> ProtectedPaths = new List<string>();
        public List<string> ProtectedExtensions = new List<string>();
        public List<string> ProtectedDrives = new List<string>();

        // Assistente de IA
        public string AiModel = "claude-opus-5-5";
        public bool AiAllowFullPaths = false;
        public bool AiEnabled = true;

        // Google Drive (API opcional)
        public string DriveClientId = "";
        public string DriveRootFolder = "Organizado pelo Sinais do PC";
        public List<string> DriveCategories = new List<string> { "Documentos", "Fotografias", "Vídeos", "Projetos", "Arquivos profissionais", "Arquivos pessoais", "Arquivos arquivados" };

        // Interface
        public bool StartWithWindows = false;
        public bool FirstRunDone = false;

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) return s;
                var d = Json.ParseObject(File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8));
                foreach (var f in typeof(AppSettings).GetFields())
                {
                    object v;
                    if (!d.TryGetValue(f.Name, out v) || v == null) continue;
                    if (f.FieldType == typeof(double) && v is double dv) f.SetValue(s, dv);
                    else if (f.FieldType == typeof(int) && v is double iv) f.SetValue(s, (int)iv);
                    else if (f.FieldType == typeof(bool) && v is bool bv) f.SetValue(s, bv);
                    else if (f.FieldType == typeof(string) && v is string sv) f.SetValue(s, sv);
                    else if (f.FieldType == typeof(List<string>) && v is List<object> lv) f.SetValue(s, lv.OfType<string>().ToList());
                }
            }
            catch (Exception ex) { AppLog.Error("config", ex); }
            return s;
        }

        public void Save()
        {
            var d = new Dictionary<string, object>();
            foreach (var f in typeof(AppSettings).GetFields()) d[f.Name] = f.GetValue(this);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(d, true), Encoding.UTF8);
            if (File.Exists(AppPaths.SettingsFile)) File.Replace(tmp, AppPaths.SettingsFile, null);
            else File.Move(tmp, AppPaths.SettingsFile);
        }
    }

    /// <summary>
    /// Segredos (chave da API do Claude, token do Google) protegidos com a DPAPI do Windows no
    /// escopo do usuário atual: só esta conta, neste computador, consegue decifrá-los.
    /// </summary>
    public static class SecretStore
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SinaisDoPC.v1.segredos");
        static readonly object _lock = new object();

        static Dictionary<string, object> ReadAll()
        {
            try
            {
                if (!File.Exists(AppPaths.SecretsFile)) return new Dictionary<string, object>();
                var raw = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.SecretsFile), Entropy, DataProtectionScope.CurrentUser);
                return Json.ParseObject(Encoding.UTF8.GetString(raw));
            }
            catch (Exception ex) { AppLog.Error("segredos", ex); return new Dictionary<string, object>(); }
        }

        public static string Get(string key)
        {
            lock (_lock) { object v; return ReadAll().TryGetValue(key, out v) ? v as string : null; }
        }

        public static void Set(string key, string value)
        {
            lock (_lock)
            {
                var all = ReadAll();
                if (string.IsNullOrEmpty(value)) all.Remove(key); else all[key] = value;
                var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Serialize(all)), Entropy, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(AppPaths.SecretsFile, data);
            }
        }

        public static bool Has(string key) => !string.IsNullOrEmpty(Get(key));
    }
}
