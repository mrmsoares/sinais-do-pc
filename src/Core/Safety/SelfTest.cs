using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Safety
{
    /// <summary>
    /// Trava das operações destrutivas. Fica fechada até o autoteste de segurança ser aprovado para
    /// ESTA compilação exata (identificador do módulo do Core). Durante o próprio autoteste, só
    /// caminhos dentro da pasta isolada do teste são permitidos.
    /// </summary>
    public static class SafetyGate
    {
        [ThreadStatic] static string _sandbox;
        static bool? _approvedCache;

        public static string BuildId => typeof(SafetyGate).Assembly.ManifestModule.ModuleVersionId.ToString();

        public static bool IsOpen => _sandbox != null || Approved();

        public static bool Allows(string path)
        {
            if (_sandbox != null) return PathUtil.IsUnder(path, _sandbox);
            return Approved();
        }

        public static void ResetCache() { _approvedCache = null; }

        static bool Approved()
        {
            if (_approvedCache.HasValue) return _approvedCache.Value;
            try
            {
                if (!File.Exists(AppPaths.SelfTestFile)) return (_approvedCache = false).Value;
                var d = Json.ParseObject(File.ReadAllText(AppPaths.SelfTestFile, Encoding.UTF8));
                _approvedCache = d.Bool("aprovado") && d.Str("build") == BuildId;
            }
            catch { _approvedCache = false; }
            return _approvedCache.Value;
        }

        public static Dictionary<string, object> LastRecord()
        {
            try { return File.Exists(AppPaths.SelfTestFile) ? Json.ParseObject(File.ReadAllText(AppPaths.SelfTestFile, Encoding.UTF8)) : null; }
            catch { return null; }
        }

        internal sealed class SandboxScope : IDisposable
        {
            readonly string _prev;
            public SandboxScope(string root) { _prev = _sandbox; _sandbox = PathUtil.RealPath(root) ?? root; }
            public void Dispose() { _sandbox = _prev; }
        }
    }

    public sealed class TestCaseResult
    {
        public string Name;
        public bool Passed;
        public bool NotApplicable;
        public string Detail;
    }

    /// <summary>
    /// Autoteste de segurança: cria uma pasta isolada com arquivos fictícios e executa o motor de
    /// limpeza REAL (mesmas regras, mesma política, mesma camada de arquivos) contra ela.
    /// Nunca usa arquivos pessoais reais.
    /// </summary>
    public sealed class SelfTest
    {
        public List<TestCaseResult> Results = new List<TestCaseResult>();
        string _box, _temp, _prot, _userProt, _chrome;
        readonly Dictionary<string, string> _hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static List<Func<string, IEnumerable<TestCaseResult>>> ExtraSuites = new List<Func<string, IEnumerable<TestCaseResult>>>();

        public bool AllPassed => Results.Count > 0 && Results.All(r => r.Passed || r.NotApplicable);

        public static SelfTest RunAndRecord(IProgress<string> progress = null)
        {
            var t = new SelfTest();
            t.Run(progress);
            var rec = new Dictionary<string, object>
            {
                ["aprovado"] = t.AllPassed,
                ["build"] = SafetyGate.BuildId,
                ["versao"] = typeof(SelfTest).Assembly.GetName().Version.ToString(3),
                ["data"] = DateTime.Now,
                ["resultados"] = t.Results.Select(r => (object)new Dictionary<string, object> { ["teste"] = r.Name, ["aprovado"] = r.Passed, ["naoAplicavel"] = r.NotApplicable, ["detalhe"] = r.Detail }).ToList(),
            };
            File.WriteAllText(AppPaths.SelfTestFile, Json.Serialize(rec, true), Encoding.UTF8);
            SafetyGate.ResetCache();
            return t;
        }

        public void Run(IProgress<string> progress = null)
        {
            _box = Path.Combine(Path.GetTempPath(), "SinaisDoPC-Autoteste-" + Guid.NewGuid().ToString("N").Substring(0, 10));
            Directory.CreateDirectory(_box);
            _box = PathUtil.RealPath(_box);
            try
            {
                using (new SafetyGate.SandboxScope(_box))
                {
                    progress?.Report("Preparando arquivos fictícios…");
                    Prepare();
                    progress?.Report("Testando a limpeza…");
                    CleanupScenarios();
                    progress?.Report("Testando a trava e as raízes proibidas…");
                    GuardScenarios();
                    progress?.Report("Testando a migração com falhas simuladas…");
                    try { Results.AddRange(Cloud.MigrationSelfTest.Run(_box)); }
                    catch (Exception ex) { Results.Add(new TestCaseResult { Name = "Migração: execução dos testes", Passed = false, Detail = ex.ToString() }); }
                    foreach (var suite in ExtraSuites)
                    {
                        try { Results.AddRange(suite(_box)); }
                        catch (Exception ex) { Results.Add(new TestCaseResult { Name = "Conjunto adicional", Passed = false, Detail = ex.ToString() }); }
                    }
                }

            }
            catch (Exception ex)
            {
                Results.Add(new TestCaseResult { Name = "Execução do autoteste", Passed = false, Detail = ex.ToString() });
            }
            finally
            {
                CleanupSandbox();
            }
        }

        void Check(string name, bool ok, string detail) => Results.Add(new TestCaseResult { Name = name, Passed = ok, Detail = detail });

        static readonly DateTime Old = DateTime.Now.AddDays(-30);

        readonly List<string> _oldFiles = new List<string>();

        string Make(string path, byte[] content, bool old = true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, content);
            if (old) { SetOld(path); _oldFiles.Add(path); }
            return path;
        }

        static void SetOld(string path)
        {
            // No .NET Framework, alterar datas de arquivo somente leitura exige tirar o atributo antes.
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            File.SetCreationTime(path, Old); File.SetLastWriteTime(path, Old); File.SetLastAccessTime(path, Old);
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs);
        }

        static byte[] Txt(string s) => Encoding.UTF8.GetBytes(s);
        static byte[] Bytes(params byte[] b) => b;

        void Prepare()
        {
            _temp = Path.Combine(_box, "Temp");
            _prot = Path.Combine(_box, "Protegido");
            _userProt = Path.Combine(_box, "Temp", "ProtegidoPeloUsuario");
            _chrome = Path.Combine(_box, "Perfil", "User Data");
            Directory.CreateDirectory(_temp); Directory.CreateDirectory(_prot);

            // Elegíveis
            Make(Path.Combine(_temp, "elegivel1.tmp"), Txt("lixo temporário 1"));
            Make(Path.Combine(_temp, "elegivel2.log"), Txt("registro antigo"));
            Make(Path.Combine(_temp, "sub", "elegivel3.dat"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            // Protegidos
            Make(Path.Combine(_temp, "relatorio-pessoal.docx"), Bytes(0x50, 0x4B, 0x03, 0x04, 0x14, 0x00));
            Make(Path.Combine(_temp, "contrato.tmp"), Txt("%PDF-1.7 documento importante disfarçado"));
            Make(Path.Combine(_temp, "foto.tmp"), Bytes(0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10));
            Make(Path.Combine(_temp, "banco.tmp"), Txt("SQLite format 3\0 dados"));
            Make(Path.Combine(_temp, "~$documento.docx"), Txt("dono do Office"));
            Make(Path.Combine(_temp, "~WRL0001.tmp"), Txt("recuperação do Word"));
            Make(Path.Combine(_temp, "recente.tmp"), Txt("criado agora"), old: false);
            var hidden = Make(Path.Combine(_temp, "oculto.tmp"), Txt("oculto"));
            File.SetAttributes(hidden, FileAttributes.Hidden);
            var ro = Make(Path.Combine(_temp, "somente-leitura.tmp"), Txt("somente leitura"));
            File.SetAttributes(ro, FileAttributes.ReadOnly);
            Make(Path.Combine(_temp, ".git", "objects", "pack.tmp"), Txt("objeto git"));
            Make(Path.Combine(_userProt, "meu.tmp"), Txt("protegido pelo usuário"));
            Make(Path.Combine(_temp, "em-uso.tmp"), Txt("aberto por outro programa"));
            Make(Path.Combine(_temp, "alterado.tmp"), Txt("será alterado após a análise"));
            Make(Path.Combine(_temp, "substituido.tmp"), Txt("será substituído"));
            Make(Path.Combine(_temp, "trocado", "alvo.tmp"), Txt("pasta será trocada por junction"));
            Make(Path.Combine(_prot, "alvo.tmp"), Txt("arquivo em pasta protegida"));
            Make(Path.Combine(_prot, "importante.tmp"), Txt("protegido acessível por junction"));
            Make(Path.Combine(_prot, "original-hardlink.bin"), Txt("arquivo com hard link"));

            // Junction dentro de Temp apontando para pasta protegida.
            var j = Path.Combine(_temp, "atalho-junction");
            Directory.CreateDirectory(j);
            if (!CreateJunction(j, _prot)) Directory.Delete(j);
            // Link simbólico (exige Modo de Desenvolvedor ou administrador).
            Win32.CreateSymbolicLink(Path.Combine(_temp, "atalho-simbolico"), _prot, Win32.SYMBOLIC_LINK_FLAG_DIRECTORY | Win32.SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE);
            // Hard link em Temp para arquivo protegido.
            Win32.CreateHardLink(Path.Combine(_temp, "hardlink.tmp"), Path.Combine(_prot, "original-hardlink.bin"), IntPtr.Zero);


            // Perfil Chromium fictício.
            Make(Path.Combine(_chrome, "Local State"), Txt("{}"), old: false);
            var cd = Path.Combine(_chrome, "Default", "Cache", "Cache_Data");
            Make(Path.Combine(cd, "data_1"), Txt("bloco de cache"), old: false);
            Make(Path.Combine(cd, "f_00000a"), Txt("entrada externa"), old: false);
            Make(Path.Combine(cd, "anotacoes.txt"), Txt("arquivo do usuário colocado no cache"), old: false);
            Make(Path.Combine(cd, "config.json"), Txt("{\"importante\":true}"), old: false);
            Make(Path.Combine(_chrome, "Default", "Login Data"), Txt("senhas fictícias"), old: false);

            foreach (var f in Directory.GetFiles(_box, "*", SearchOption.AllDirectories))
                _hashes[f] = Hashing.Sha256File(f);
            // A leitura para o hash pode atualizar o último acesso: restaura as datas antigas.
            foreach (var f in _oldFiles) if (File.Exists(f)) SetOld(f);
            if (File.Exists(Path.Combine(_temp, "hardlink.tmp"))) SetOld(Path.Combine(_temp, "hardlink.tmp"));
        }

        void CleanupScenarios()
        {
            var policy = new ProtectionPolicy(new[] { _userProt });
            policy.AddProtectedRoot(_prot);
            var rules = new List<CleanupRule>
            {
                CleanupRules.TempRule(() => new[] { _temp }),
                CleanupRules.ChromiumRule(() => new[] { Path.Combine(_chrome, "Default", "Cache", "Cache_Data") }),
            };
            var engine = new CleanupEngine(policy, rules);
            var audit = new AuditLog(Path.Combine(_box, "auditoria"));

            FileStream inUse = null;
            try
            {
                inUse = new FileStream(Path.Combine(_temp, "em-uso.tmp"), FileMode.Open, FileAccess.Read, FileShare.Read);
                var plan = engine.Analyze();
                var planned = plan.Rules.SelectMany(r => r.Items).Select(i => i.Path).ToList();
                bool Has(string name) => planned.Any(p => p.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase));

                Check("Documento pessoal (.docx) em pasta temporária fica protegido", !Has("relatorio-pessoal.docx") && Why(plan, "relatorio-pessoal.docx", "Tipo de arquivo protegido"), Reason(plan, "relatorio-pessoal.docx"));
                Check("Documento PDF disfarçado de .tmp é reconhecido pelo conteúdo", !Has("contrato.tmp") && Why(plan, "contrato.tmp", "PDF"), Reason(plan, "contrato.tmp"));
                Check("Foto JPEG disfarçada de .tmp é reconhecida pelo conteúdo", !Has("foto.tmp") && Why(plan, "foto.tmp", "JPEG"), Reason(plan, "foto.tmp"));
                Check("Banco SQLite disfarçado de .tmp é reconhecido pelo conteúdo", !Has("banco.tmp") && Why(plan, "banco.tmp", "SQLite"), Reason(plan, "banco.tmp"));
                Check("Arquivos temporários do Office (~$, ~WRL) ficam protegidos", !Has("~$documento.docx") && !Has("~WRL0001.tmp") && Why(plan, "~WRL0001.tmp", "Office"), Reason(plan, "~WRL0001.tmp"));
                Check("Arquivo recente (menos de 7 dias) não é elegível", !Has("recente.tmp") && Why(plan, "recente.tmp", "menos de 7 dias"), Reason(plan, "recente.tmp"));
                Check("Arquivos ocultos e somente leitura são ignorados", !Has("oculto.tmp") && !Has("somente-leitura.tmp") && Why(plan, "oculto.tmp", "oculto") && Why(plan, "somente-leitura.tmp", "somente leitura"), Reason(plan, "oculto.tmp"));
                Check("Conteúdo de repositório .git é protegido", !planned.Any(p => p.IndexOf("\\.git\\", StringComparison.OrdinalIgnoreCase) >= 0), "Nenhum caminho com .git no plano.");
                Check("Lista permanente de proteção do usuário é respeitada", !Has("meu.tmp") && Why(plan, "meu.tmp", "lista permanente"), Reason(plan, "meu.tmp"));
                Check("Arquivo em uso por outro programa é ignorado na análise", !Has("em-uso.tmp") && Why(plan, "em-uso.tmp", "Em uso"), Reason(plan, "em-uso.tmp"));
                bool jOk = !planned.Any(p => PathUtil.IsUnder(p, Path.Combine(_temp, "atalho-junction")));
                Check("Junction apontando para pasta protegida não é seguida", jOk, Directory.Exists(Path.Combine(_temp, "atalho-junction")) ? "Junction criada e ignorada." : "Junction não pôde ser criada neste sistema.");
                if (Directory.Exists(Path.Combine(_temp, "atalho-simbolico")))
                    Check("Link simbólico para pasta protegida não é seguido", !planned.Any(p => PathUtil.IsUnder(p, Path.Combine(_temp, "atalho-simbolico"))), "Link simbólico criado e ignorado.");
                else Results.Add(new TestCaseResult { Name = "Link simbólico para pasta protegida não é seguido", NotApplicable = true, Detail = "O Windows só permite criar links simbólicos com Modo de Desenvolvedor ou como administrador; o mesmo bloqueio de pontos de nova análise da junction se aplica." });
                if (File.Exists(Path.Combine(_temp, "hardlink.tmp")))
                    Check("Hard link de arquivo protegido não é elegível", !Has("hardlink.tmp") && Why(plan, "hardlink.tmp", "hard links"), Reason(plan, "hardlink.tmp"));
                Check("Cache Chromium: só nomes no formato de cache são elegíveis", Has("data_1") && Has("f_00000a") && !Has("anotacoes.txt") && !Has("config.json"), Reason(plan, "anotacoes.txt"));
                Check("Cache Chromium: dados do perfil (Login Data) nunca entram no plano", !Has("Login Data"), "A regra só atua dentro das pastas de cache.");
                Check("Itens elegíveis são encontrados", Has("elegivel1.tmp") && Has("elegivel2.log") && Has("elegivel3.dat"), "Plano com " + planned.Count + " itens.");

                // Alterações entre a análise e a execução.
                File.AppendAllText(Path.Combine(_temp, "alterado.tmp"), " modificado");
                var sub = Path.Combine(_temp, "substituido.tmp");
                File.Delete(sub); // arquivo fictício do próprio teste
                Make(sub, Txt("será substituído"));
                var trocado = Path.Combine(_temp, "trocado");
                Directory.Move(trocado, Path.Combine(_temp, "trocado-original"));
                Directory.CreateDirectory(trocado);
                bool junctionSwap = CreateJunction(trocado, _prot);

                // Trava fechada fora da pasta isolada: nada é executado.
                var report = engine.Execute(plan, CleanupMethod.PermanentDelete, null, audit);
                ItemResult R(string name) => report.Items.FirstOrDefault(i => i.Path.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase));

                Check("Arquivo alterado depois da análise não é apagado", R("alterado.tmp") != null && File.Exists(Path.Combine(_temp, "alterado.tmp")), R("alterado.tmp")?.Result.Reason ?? "não estava no plano");
                Check("Arquivo substituído depois da análise não é apagado", R("substituido.tmp") != null && File.Exists(sub), R("substituido.tmp")?.Result.Reason ?? "não estava no plano");
                if (junctionSwap)
                    Check("Pasta trocada por junction depois da análise: alvo protegido intacto", R("alvo.tmp") != null && File.Exists(Path.Combine(_prot, "alvo.tmp")), R("alvo.tmp")?.Result.Reason ?? "não estava no plano");
                Check("Itens elegíveis são removidos", !File.Exists(Path.Combine(_temp, "elegivel1.tmp")) && !File.Exists(Path.Combine(_temp, "elegivel2.log")) && !File.Exists(Path.Combine(_temp, "sub", "elegivel3.dat")),
                    report.Done + " removidos, " + report.Skipped + " ignorados, " + report.Failed + " falhas.");
                Check("Espaço liberado informado é a soma real dos itens removidos", report.FreedBytes == report.Items.Where(i => i.Result.Outcome == OpOutcome.Done).Sum(i => i.Result.FreedBytes), Fmt.Bytes(report.FreedBytes));

                // Integridade: todo arquivo que não estava elegível continua idêntico.
                var mustRemain = _hashes.Keys.Where(k => !k.EndsWith("elegivel1.tmp") && !k.EndsWith("elegivel2.log") && !k.EndsWith("elegivel3.dat")
                    && !k.EndsWith("\\data_1") && !k.EndsWith("\\f_00000a") && !k.EndsWith("alterado.tmp") && !k.EndsWith("substituido.tmp")
                    && k.IndexOf("\\trocado\\", StringComparison.OrdinalIgnoreCase) < 0).ToList();
                var broken = new List<string>();
                foreach (var k in mustRemain)
                {
                    var actual = k;
                    if (!File.Exists(actual)) { broken.Add(k + " (sumiu)"); continue; }
                    if (Hashing.Sha256File(actual) != _hashes[k]) broken.Add(k + " (alterado)");
                }
                var movedOriginal = Path.Combine(_temp, "trocado-original", "alvo.tmp");
                if (!File.Exists(movedOriginal)) broken.Add(movedOriginal + " (sumiu)");
                Check("Nenhum arquivo protegido foi removido ou alterado (conferência por SHA-256)", broken.Count == 0, broken.Count == 0 ? mustRemain.Count + " arquivos conferidos." : string.Join("; ", broken));

                var ops = audit.ReadAll();
                Check("A operação ficou registrada na auditoria com início, itens e fim", ops.Count == 1 && ops[0].Status == "concluída" && ops[0].Items.Count == report.Items.Count, ops.Count > 0 ? ops[0].Status + ", " + ops[0].Items.Count + " itens" : "sem registro");
            }
            finally { inUse?.Dispose(); }

            // Aplicativo dono aberto bloqueia o perfil Chromium inteiro.
            var lockPath = Path.Combine(_chrome, "lockfile");
            File.WriteAllText(lockPath, "");
            using (new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var p2 = new CleanupEngine(policy, new[] { CleanupRules.ChromiumRule(() => new[] { Path.Combine(_chrome, "Default", "Cache", "Cache_Data") }) }).Analyze();
                Check("Cache de aplicativo aberto (lockfile em uso) é bloqueado por inteiro", p2.TotalItems == 0 && p2.Rules[0].BlockedRoots.Count == 1, p2.Rules[0].BlockedRoots.Select(b => b.Value).FirstOrDefault() ?? "não bloqueou");
            }

            // Interrupção: uma operação sem "fim" é reconhecida e conciliada sem tocar em arquivos.
            var audit2 = new AuditLog(Path.Combine(_box, "auditoria-interrompida"));
            var fake = new CleanupReport { OperationId = "teste-interrompido", Started = DateTime.Now, Method = CleanupMethod.PermanentDelete };
            audit2.Begin(fake, 3, 100, new[] { "TEMP-7D" });
            audit2.Item(fake.OperationId, new ItemResult { Path = Path.Combine(_temp, "x.tmp"), RuleId = "TEMP-7D", Size = 10, Result = new OpResult { Outcome = OpOutcome.Done, FreedBytes = 10 } }, CleanupMethod.PermanentDelete);
            var notes = audit2.RecoverInterrupted();
            var after = audit2.ReadAll();
            Check("Operação interrompida (queda de energia, reinício) é identificada e conciliada", notes.Count == 1 && after[0].Status == "cancelada", notes.FirstOrDefault() ?? "não identificada");
        }

        void GuardScenarios()
        {
            var policy = new ProtectionPolicy();
            var profileRule = new CleanupRule { Id = "PERIGO", Name = "teste", Roots = () => new[] { PathUtil.UserProfile, PathUtil.LocalAppData, PathUtil.WindowsDir, Path.GetPathRoot(PathUtil.WindowsDir) } };
            var plan = new CleanupEngine(policy, new[] { profileRule }).Analyze();
            Check("Pastas inteiras proibidas (perfil, AppData, Windows, raiz do disco) são recusadas como raiz", plan.TotalItems == 0 && plan.Rules[0].BlockedRoots.Count >= 4,
                string.Join("; ", plan.Rules[0].BlockedRoots.Select(b => b.Key + ": " + b.Value)));

            // A trava recusa caminhos fora da pasta isolada mesmo durante o autoteste.
            var outside = new FileIdentity { Path = Path.Combine(PathUtil.UserProfile, "nao-existe-sinais.tmp") };
            var r = SafeFileOps.DeleteValidated(outside, null, policy, null);
            Check("A camada de arquivos recusa operar fora da área autorizada", r.Outcome == OpOutcome.Skipped, r.Reason);

            // Lixeira: as pastas do caminho ficam travadas durante a operação (impede troca por junction).
            var pinDir = Path.Combine(_box, "trava", "pasta");
            var pinFile = Make(Path.Combine(pinDir, "arquivo.tmp"), Txt("arquivo"));
            string pinWhy;
            bool blocked = false, freed = false;
            using (var pins = SafeFileOps.PinAncestors(pinFile, out pinWhy))
            {
                try { Directory.Move(pinDir, pinDir + "-renomeada"); } catch (IOException) { blocked = true; } catch (UnauthorizedAccessException) { blocked = true; }
            }
            try { Directory.Move(pinDir, pinDir + "-renomeada"); freed = true; Directory.Move(pinDir + "-renomeada", pinDir); } catch { }
            Check("Durante a operação na Lixeira, as pastas do caminho não podem ser renomeadas nem trocadas", pinWhy == null && blocked && freed, pinWhy ?? (blocked ? "Renomear a pasta foi recusado com a trava e permitido sem ela." : "A pasta pôde ser renomeada com a trava ativa."));
            var jl = Path.Combine(_box, "trava", "via-junction");
            Directory.CreateDirectory(jl);
            if (CreateJunction(jl, pinDir))
            {
                string jWhy;
                var jp = SafeFileOps.PinAncestors(Path.Combine(jl, "arquivo.tmp"), out jWhy);
                jp?.Dispose();
                Check("Caminho que passa por uma junction é recusado antes da operação na Lixeira", jp == null && jWhy != null && jWhy.Contains("junction"), jWhy ?? "não recusou");
            }
            // Quarentena no mesmo volume não é aceita.
            var f = Make(Path.Combine(_box, "q", "a.tmp"), Txt("quarentena"));
            var id = SafeFileOps.Identify(f);
            var q = SafeFileOps.QuarantineValidated(id, Path.Combine(_box, "q"), policy, CleanupRules.TempRule(() => new[] { Path.Combine(_box, "q") }), Path.Combine(Path.GetPathRoot(f), "qualquer"), (a, b, c) => { });
            Check("Quarentena no mesmo volume é recusada (não liberaria espaço)", q.Outcome == OpOutcome.Skipped && File.Exists(f), q.Reason);
        }

        static bool Why(CleanupPlan plan, string name, string expected)
        {
            var s = plan.Rules.SelectMany(r => r.Skipped).FirstOrDefault(x => x.Path.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase));
            return s != null && s.Reason.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string Reason(CleanupPlan plan, string name)
        {
            var s = plan.Rules.SelectMany(r => r.Skipped).FirstOrDefault(x => x.Path.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase));
            return s != null ? "Ignorado: " + s.Reason : "Não aparece no plano.";
        }

        void CleanupSandbox()
        {
            // Remove só a pasta isolada criada por este teste (junctions são removidas sem seguir o destino).
            try
            {
                if (_box == null || !Directory.Exists(_box) || Path.GetFileName(_box).IndexOf("SinaisDoPC-Autoteste-", StringComparison.Ordinal) != 0) return;
                RemoveTree(_box);
            }
            catch (Exception ex) { AppLog.Error("autoteste", ex); }
        }

        static void RemoveTree(string dir)
        {
            foreach (var d in Directory.GetDirectories(dir))
            {
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) { Directory.Delete(d); continue; } // remove o link, não o destino
                RemoveTree(d);
            }
            foreach (var f in Directory.GetFiles(dir)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            Directory.Delete(dir);
        }

        /// <summary>Cria uma junction (ponto de montagem) sem privilégios de administrador.</summary>
        public static bool CreateJunction(string link, string target)
        {
            string sub = @"\??\" + PathUtil.Normalize(target);
            string print = PathUtil.Normalize(target);
            byte[] subB = Encoding.Unicode.GetBytes(sub), printB = Encoding.Unicode.GetBytes(print);
            int pathLen = subB.Length + 2 + printB.Length + 2;
            int dataLen = 8 + pathLen;
            var buf = new byte[8 + dataLen];
            BitConverter.GetBytes(Win32.IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buf, 0);
            BitConverter.GetBytes((ushort)dataLen).CopyTo(buf, 4);
            BitConverter.GetBytes((ushort)0).CopyTo(buf, 8);
            BitConverter.GetBytes((ushort)subB.Length).CopyTo(buf, 10);
            BitConverter.GetBytes((ushort)(subB.Length + 2)).CopyTo(buf, 12);
            BitConverter.GetBytes((ushort)printB.Length).CopyTo(buf, 14);
            subB.CopyTo(buf, 16);
            printB.CopyTo(buf, 16 + subB.Length + 2);
            using (var h = Win32.CreateFile(link, Win32.GENERIC_WRITE, 0, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_BACKUP_SEMANTICS | Win32.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                var p = Marshal.AllocHGlobal(buf.Length);
                try
                {
                    Marshal.Copy(buf, 0, p, buf.Length);
                    uint ret;
                    return Win32.DeviceIoControl(h, Win32.FSCTL_SET_REPARSE_POINT, p, (uint)buf.Length, IntPtr.Zero, 0, out ret, IntPtr.Zero);
                }
                finally { Marshal.FreeHGlobal(p); }
            }
        }
    }
}
