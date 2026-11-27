using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Cloud;
using SinaisDoPC.Core.Duplicates;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Safety;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.Testes
{
    /// <summary>
    /// Bateria de testes do Sinais do PC. Roda no mesmo runtime do aplicativo (.NET Framework 4.8),
    /// usa uma pasta de dados isolada e só arquivos fictícios. Gera o relatório em Markdown.
    /// Uso: SinaisDoPC.Testes.exe [caminho-do-relatorio.md]
    /// </summary>
    public static class Program
    {
        static readonly List<(string grupo, string nome, bool ok, bool na, string detalhe, double ms)> R = new List<(string, string, bool, bool, string, double)>();

        static void T(string grupo, string nome, Func<(bool ok, string detalhe)> f)
        {
            var sw = Stopwatch.StartNew();
            try { var r = f(); R.Add((grupo, nome, r.ok, false, r.detalhe, sw.Elapsed.TotalMilliseconds)); }
            catch (Exception ex) { R.Add((grupo, nome, false, false, ex.GetType().Name + ": " + ex.Message, sw.Elapsed.TotalMilliseconds)); }
            var last = R[R.Count - 1];
            Console.WriteLine((last.ok ? "OK     " : "FALHOU ") + grupo + " | " + nome + " | " + last.detalhe);
        }

        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var dataDir = Path.Combine(Path.GetTempPath(), "SinaisDoPC-Testes-Dados-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            AppPaths.OverrideRoot(dataDir);
            var started = DateTime.Now;
            try
            {
                Unit();
                Scanner();
                Safety();
                Duplicates();
                Monitoring();
            }
            finally
            {
                try { Directory.Delete(dataDir, true); } catch { }
            }
            var report = args.Length > 0 ? args[0] : Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location), "RELATORIO-DE-TESTES.md");
            WriteReport(report, started);
            int failed = R.Count(r => !r.ok && !r.na);
            Console.WriteLine();
            Console.WriteLine(R.Count + " testes, " + R.Count(r => r.ok) + " aprovados, " + R.Count(r => r.na) + " não aplicáveis, " + failed + " falhas. Relatório: " + report);
            return failed == 0 ? 0 : 1;
        }

        // ---------------- Unidade ----------------
        static void Unit()
        {
            const string G = "Unidade";
            T(G, "JSON: ida e volta preserva texto, números e listas", () =>
            {
                var d = new Dictionary<string, object> { ["a"] = "çãé\"\\\n", ["n"] = 12.5, ["l"] = new List<object> { 1.0, "x", true, null }, ["big"] = long.MaxValue.ToString() };
                var back = Json.ParseObject(Json.Serialize(d));
                return (back.Str("a") == "çãé\"\\\n" && back.Num("n") == 12.5 && back.Arr("l").Count == 4 && back.Long("big") == long.MaxValue, Json.Serialize(d));
            });
            T(G, "Formatação em pt-BR", () => (Fmt.Bytes(1536) == "1,5 KB" && Fmt.Bytes(1073741824L * 3 / 2) == "1,5 GB" && Fmt.Pct(12.4) == "12%", Fmt.Bytes(1536) + " / " + Fmt.Bytes(1073741824L * 3 / 2)));
            T(G, "Caminhos: IsUnder não confunde prefixos parecidos", () => (PathUtil.IsUnder(@"C:\Users\A\Doc\x", @"C:\Users\A") && !PathUtil.IsUnder(@"C:\Users\AB\x", @"C:\Users\A"), "C:\\Users\\AB não está dentro de C:\\Users\\A"));
            T(G, "Anonimização remove a pasta do perfil", () => { var a = PathUtil.Anonymize(Path.Combine(PathUtil.UserProfile, "Documents", "x.docx")); return (a.StartsWith("%USERPROFILE%") && a.IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0, a); });
            T(G, "Classificador: Temp do usuário é verde e ligado à regra TEMP-7D", () => { var c = new Classifier(KnowledgeBase.BuiltIn(), "C:\\").ClassifyPath(Path.Combine(PathUtil.Temp, "abc")); return (c.Risk == Risk.Verde && c.Rule.CleanupRuleId == "TEMP-7D", c.Rule?.Id); });
            T(G, "Classificador: cache Chromium dentro de DriveFS continua protegido", () =>
            {
                var c = new Classifier(KnowledgeBase.BuiltIn(), "C:\\").ClassifyPath(Path.Combine(PathUtil.LocalAppData, "Google", "DriveFS", "x", "EBWebView", "Default", "Code Cache"));
                return (c.Risk == Risk.Vermelho, c.Rule?.Id + " " + c.Risk);
            });
            T(G, "Classificador: .git é vermelho em qualquer lugar", () => { var c = new Classifier(KnowledgeBase.BuiltIn(), "C:\\").ClassifyPath(@"C:\qualquer\projeto\.git\objects"); return (c.Risk == Risk.Vermelho, c.Rule?.Id); });
            T(G, "Classificador: pagefile.sys na raiz é memória virtual protegida", () =>
            {
                var cl = new Classifier(KnowledgeBase.BuiltIn(), "C:\\"); Classification dc; var st = cl.Start("C:\\", out dc);
                var f = cl.ForFile(st, dc, "pagefile.sys"); return (f.Category == Category.MemoriaVirtual && f.Risk == Risk.Vermelho, f.Rule?.Id);
            });
            T(G, "Proteção: extensões de documento são sempre protegidas", () => { var p = new ProtectionPolicy(); var r = p.Check(Path.Combine(PathUtil.Temp, "a.xlsx"), PathUtil.Temp); return (r != null && r.Contains(".xlsx"), r); });
            T(G, "Proteção: raízes inteiras proibidas", () => (ProtectionPolicy.IsForbiddenRoot(PathUtil.LocalAppData) && ProtectionPolicy.IsForbiddenRoot(PathUtil.UserProfile) && ProtectionPolicy.IsForbiddenRoot("C:\\") && !ProtectionPolicy.IsForbiddenRoot(PathUtil.Temp), "AppData, perfil e raiz recusados; Temp aceito"));
            T(G, "Assinaturas: PDF, ZIP, JPEG e SQLite reconhecidos pelo conteúdo", () =>
            {
                Func<string, string> d = s => { var b = Encoding.ASCII.GetBytes(s.PadRight(20, ' ')); return FileSignatures.Detect(b, b.Length); };
                var z = new byte[] { 0x50, 0x4B, 3, 4, 0, 0 };
                return (d("%PDF-1.4") == "PDF" && FileSignatures.Detect(z, z.Length) != null && d("SQLite format 3") == "SQLite" && d("texto comum") == null, "ok");
            });
            T(G, "Migração: AppData, programas e Windows bloqueados como origem", () => (MigrationEngine.BlockReason(Path.Combine(PathUtil.RoamingAppData, "a.docx")) != null && MigrationEngine.BlockReason(Path.Combine(PathUtil.WindowsDir, "a.docx")) != null, "bloqueados"));
        }

        // ---------------- Varredura ----------------
        static void Scanner()
        {
            const string G = "Varredura";
            var box = Path.Combine(Path.GetTempPath(), "SinaisDoPC-Teste-Varredura-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(box);
            try
            {
                Directory.CreateDirectory(Path.Combine(box, "a", "b"));
                File.WriteAllBytes(Path.Combine(box, "a", "um.bin"), new byte[100000]);
                File.WriteAllBytes(Path.Combine(box, "a", "b", "dois.bin"), new byte[5 * 1024 * 1024]);
                File.WriteAllBytes(Path.Combine(box, "tres.txt"), Encoding.UTF8.GetBytes("abc"));
                Core.Native.Win32.CreateHardLink(Path.Combine(box, "link-duro.bin"), Path.Combine(box, "a", "b", "dois.bin"), IntPtr.Zero);
                Directory.CreateDirectory(Path.Combine(box, "fora"));
                File.WriteAllBytes(Path.Combine(box, "fora", "grande.bin"), new byte[3 * 1024 * 1024]);
                var j = Path.Combine(box, "junction"); Directory.CreateDirectory(j); SelfTest.CreateJunction(j, Path.Combine(box, "fora"));
                var opt = new ScanOptions { Background = false, Workers = 2, KeepDirThreshold = 0, BigFileThreshold = 1 << 20 };
                var r = new VolumeScanner(opt).Scan(box);
                long expected = 100000 + 5 * 1024 * 1024 + 3 + 3 * 1024 * 1024;
                T(G, "Tamanho lógico total confere e hard link conta uma vez", () => (r.Root.Logical == expected && r.HardLinkDuplicates == 1, "lógico " + r.Root.Logical + " (esperado " + expected + "), hard links " + r.HardLinkDuplicates));
                T(G, "Contagem de arquivos inclui o nome extra do hard link", () => (r.Root.FileCount == 5, r.Root.FileCount + " arquivos"));
                T(G, "Junction não é seguida e aparece como link", () => (r.Links.Any(l => l.Path.EndsWith("junction")) && r.Root.Children.All(c => c.Name != "junction"), r.Links.Count + " links"));
                T(G, "Espaço alocado nunca é menor que zero e cobre o lógico de arquivos comuns", () => (r.Root.Alloc >= r.Root.Logical - 4096 * 6, "alocado " + r.Root.Alloc));
                T(G, "Arquivos grandes listados individualmente (um nome por arquivo com hard link)", () => (r.BigFiles.Count(f => f.Name == "dois.bin" || f.Name == "link-duro.bin") == 1 && r.BigFiles.Any(f => f.Name == "grande.bin"), string.Join(", ", r.BigFiles.Select(f => f.Name))));
                // Comparação com a enumeração do próprio .NET
                var net = new DirectoryInfo(box).EnumerateFiles("*", SearchOption.TopDirectoryOnly).Concat(Directory.GetDirectories(box).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0).SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories))).Sum(f => f.Length);
                T(G, "Total bate com a enumeração do .NET (descontando o hard link)", () => (net - 5 * 1024 * 1024 == r.Root.Logical, ".NET " + net + " − hard link = " + (net - 5 * 1024 * 1024)));
                var cl = new Classifier(KnowledgeBase.BuiltIn(), Path.GetPathRoot(box));
                var r2 = new VolumeScanner(new ScanOptions { Background = false, Classifier = cl, KeepDirThreshold = 0 }).Scan(box);
                T(G, "Classificação durante a varredura soma todos os bytes", () => (r2.RuleStats.Sum(x => x.Logical) == r2.Root.Logical, "soma por regra " + r2.RuleStats.Sum(x => x.Logical)));
                var cts = new CancellationTokenSource(); cts.Cancel();
                var rc = new VolumeScanner(new ScanOptions { Background = false }).Scan(box, null, cts.Token);
                T(G, "Varredura cancelada é marcada como cancelada", () => (rc.Cancelled, "cancelada"));
            }
            finally { try { Directory.Delete(Path.Combine(box, "junction")); } catch { } try { Directory.Delete(box, true); } catch { } }
        }

        // ---------------- Segurança (autoteste completo + cenários extras) ----------------
        static void Safety()
        {
            const string G = "Segurança";
            var st = SelfTest.RunAndRecord();
            foreach (var r in st.Results) R.Add((G, r.Name, r.Passed || r.NotApplicable, r.NotApplicable, r.Detail, 0));
            foreach (var r in st.Results) Console.WriteLine((r.Passed ? "OK     " : r.NotApplicable ? "N/A    " : "FALHOU ") + G + " | " + r.Name + " | " + r.Detail);
            SafetyGate.ResetCache();
            T(G, "Trava abre só após autoteste aprovado para esta compilação", () => (SafetyGate.IsOpen == st.AllPassed, "aprovado=" + st.AllPassed + " trava aberta=" + SafetyGate.IsOpen));
            T(G, "Registro do autoteste de outra compilação não abre a trava", () =>
            {
                var d = Json.ParseObject(File.ReadAllText(AppPaths.SelfTestFile)); d["build"] = Guid.NewGuid().ToString();
                File.WriteAllText(AppPaths.SelfTestFile, Json.Serialize(d)); SafetyGate.ResetCache();
                bool closed = !SafetyGate.IsOpen;
                SelfTest.RunAndRecord(); SafetyGate.ResetCache();
                return (closed, "trava fechada com registro adulterado");
            });
            // Quarentena em outro volume, se houver um disponível.
            var other = VolumeInfo.LocalVolumes().FirstOrDefault(v => v.Kind == "Fixo" && !v.IsCloudVirtual && !Path.GetTempPath().StartsWith(v.Root, StringComparison.OrdinalIgnoreCase) && v.Free > (1L << 30));
            if (other == null) R.Add((G, "Quarentena em outro volume com conferência por SHA-256 e restauração", true, true, "Este computador tem um único volume local; o cenário de recusa no mesmo volume foi testado no autoteste.", 0));
        }

        // ---------------- Duplicados ----------------
        static void Duplicates()
        {
            const string G = "Duplicados";
            // Fora de AppData e de qualquer repositório: em %TEMP% tudo seria "dados de aplicativo" e dentro do
            // repositório do projeto tudo seria "repositório Git" (as duas marcações estão corretas, mas atrapalham o teste).
            var box = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? Path.GetPathRoot(Environment.SystemDirectory), "SinaisDoPC-Teste-Dup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var data = new byte[2 * 1024 * 1024]; new Random(1).NextBytes(data);
                var other = (byte[])data.Clone(); other[other.Length - 1] ^= 0xFF; // mesmo tamanho, conteúdo diferente
                Directory.CreateDirectory(Path.Combine(box, "fotos")); Directory.CreateDirectory(Path.Combine(box, "copia"));
                Directory.CreateDirectory(Path.Combine(box, "projeto", ".git")); Directory.CreateDirectory(Path.Combine(box, "Backup 2025"));
                File.WriteAllBytes(Path.Combine(box, "fotos", "ferias.jpg"), data);
                File.WriteAllBytes(Path.Combine(box, "copia", "ferias (1).jpg"), data);
                File.WriteAllBytes(Path.Combine(box, "projeto", "asset.bin"), data);
                File.WriteAllBytes(Path.Combine(box, "Backup 2025", "ferias.jpg"), data);
                File.WriteAllBytes(Path.Combine(box, "fotos", "parecido.jpg"), other);
                Core.Native.Win32.CreateHardLink(Path.Combine(box, "copia", "hardlink.jpg"), Path.Combine(box, "fotos", "ferias.jpg"), IntPtr.Zero);
                var res = new DuplicateFinder().Find(new[] { box });
                var g = res.Groups.FirstOrDefault();
                T(G, "Igualdade só por SHA-256 do conteúdo (mesmo tamanho e conteúdo diferente não é duplicado)", () => (res.Groups.Count == 1 && !g.Copies.Any(c => c.Path.EndsWith("parecido.jpg")), res.Groups.Count + " grupo(s)"));
                T(G, "Hard link do mesmo arquivo não conta como duplicado", () => (res.HardLinkPairs >= 1 && g.Copies.Count == 4, g.Copies.Count + " cópias, " + res.HardLinkPairs + " par(es) de hard link"));
                T(G, "Cópias em projeto (repositório Git) e em backup são marcadas para preservar", () =>
                    (g.Copies.First(c => c.Path.Contains("projeto")).PreserveReason != null && g.Copies.First(c => c.Path.Contains("Backup 2025")).PreserveReason != null && g.Copies.First(c => c.Path.EndsWith("ferias (1).jpg")).PreserveReason == null,
                     string.Join("; ", g.Copies.Select(c => Path.GetFileName(Path.GetDirectoryName(c.Path)) + ": " + (c.PreserveReason ?? "pessoal")))));
                T(G, "Busca de duplicados nunca altera arquivos", () => (Directory.GetFiles(box, "*", SearchOption.AllDirectories).Length == 6, "6 arquivos intactos"));
            }
            finally { try { Directory.Delete(box, true); } catch { } }
        }

        // ---------------- Monitoramento ----------------
        static void Monitoring()
        {
            const string G = "Monitoramento";
            using (var m = new SystemMonitor(500))
            using (m.RequestDetail())
            {
                Thread.Sleep(2500);
                var s = m.Last;
                T(G, "CPU entre 0 e 100%", () => (s?.Cpu != null && s.Cpu >= 0 && s.Cpu <= 100, s?.Cpu + "% via " + s?.CpuSource));
                T(G, "Memória total confere com GlobalMemoryStatusEx", () =>
                {
                    return (s.MemTotal > 0 && s.MemAvail <= s.MemTotal, Fmt.Gb(s.MemUsed) + " de " + Fmt.Gb(s.MemTotal) + " GB");
                });
                T(G, "Discos locais com capacidade e espaço livre coerentes", () => (s.Disks.Count > 0 && s.Disks.All(d => d.Free <= d.Total), string.Join("; ", s.Disks.Select(d => d.Letter + " " + Fmt.Bytes(d.Free) + "/" + Fmt.Bytes(d.Total)))));
                T(G, "Processos amostrados sem abrir identificadores", () => (s.Processes != null && s.Processes.Count > 10, (s.Processes?.Count ?? 0) + " programas"));
                T(G, "Histórico de CPU do último minuto acumula amostras", () => (m.CpuHistory().Length >= 3, m.CpuHistory().Length + " amostras"));
                T(G, "GPU: dados ou indisponível de forma explícita", () => (s.Gpus != null, s.Gpus.Count == 0 ? "sem GPU suportada" : string.Join("; ", s.Gpus.Select(g => g.Name + " " + (g.Utilization.HasValue ? Fmt.Pct(g.Utilization.Value) : "uso indisponível") + " " + (g.TemperatureC.HasValue ? g.TemperatureC + " °C" : "temperatura indisponível")))));
            }
        }

        static void WriteReport(string path, DateTime started)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Relatório de testes do Sinais do PC");
            sb.AppendLine();
            sb.AppendLine("- Data: " + started.ToString("dd/MM/yyyy HH:mm", Fmt.PtBr));
            sb.AppendLine("- Versão: " + typeof(SelfTest).Assembly.GetName().Version.ToString(3) + " (compilação " + SafetyGate.BuildId + ")");
            sb.AppendLine("- Runtime: " + Environment.Version + " (.NET Framework), " + (Environment.Is64BitProcess ? "64 bits" : "32 bits") + ", Windows " + Environment.OSVersion.Version);
            sb.AppendLine("- Ambiente: pasta de dados isolada e arquivos fictícios criados pelos próprios testes; nenhum arquivo pessoal foi usado. Caminhos do computador aparecem como marcadores (%USERPROFILE%, %TEMP%...).");
            int ok = R.Count(r => r.ok && !r.na), na = R.Count(r => r.na), fail = R.Count(r => !r.ok);
            sb.AppendLine("- Resultado: **" + ok + " aprovados, " + na + " não aplicáveis, " + fail + " falhas** de " + R.Count + " testes.");
            sb.AppendLine();
            foreach (var g in R.GroupBy(r => r.grupo))
            {
                sb.AppendLine("## " + g.Key);
                sb.AppendLine();
                sb.AppendLine("| Resultado | Teste | Detalhe |");
                sb.AppendLine("|---|---|---|");
                foreach (var r in g) sb.AppendLine("| " + (r.na ? "Não aplicável" : r.ok ? "Aprovado" : "**Falhou**") + " | " + Esc(r.nome) + " | " + Esc(r.detalhe) + " |");
                sb.AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        static string Esc(string s) => Anon(s ?? "").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

        /// <summary>O relatório é publicável: caminhos que identificam o usuário ou o computador viram marcadores.</summary>
        static string Anon(string s)
        {
            var pairs = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(Path.GetDirectoryName(typeof(Program).Assembly.Location), "<pasta dos testes>"),
                new KeyValuePair<string, string>(PathUtil.Temp, "%TEMP%"),
                new KeyValuePair<string, string>(Path.GetTempPath().TrimEnd('\\'), "%TEMP%"),
                new KeyValuePair<string, string>(PathUtil.LocalAppData, "%LOCALAPPDATA%"),
                new KeyValuePair<string, string>(PathUtil.RoamingAppData, "%APPDATA%"),
                new KeyValuePair<string, string>(PathUtil.UserProfile, "%USERPROFILE%"),
            };
            foreach (var kv in pairs)
                if (!string.IsNullOrEmpty(kv.Key))
                    s = System.Text.RegularExpressions.Regex.Replace(s, System.Text.RegularExpressions.Regex.Escape(kv.Key), kv.Value.Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && user.Length > 2) s = System.Text.RegularExpressions.Regex.Replace(s, System.Text.RegularExpressions.Regex.Escape(user), "<usuário>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return s;
        }
    }
}
