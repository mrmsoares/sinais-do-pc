using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SinaisDoPC.Core.Safety
{
    /// <summary>
    /// Regra de limpeza. Bloqueio por padrão: um arquivo só é elegível se casar com uma regra
    /// específica, documentada e validada, e passar em todas as verificações de segurança.
    /// </summary>
    public sealed class CleanupRule
    {
        public string Id;
        public string Name;
        public string Description;
        /// <summary>Por que estes arquivos são descartáveis e regeneráveis, e qual a evidência.</summary>
        public string Evidence;
        public string Regenerates;
        /// <summary>Raízes onde a regra atua (resolvidas neste PC).</summary>
        public Func<IEnumerable<string>> Roots;
        public bool Recursive = true;
        /// <summary>Idade mínima pela data mais recente entre criação, modificação e último acesso.</summary>
        public TimeSpan MinAge = TimeSpan.Zero;
        /// <summary>Lista de nomes de arquivo permitidos (expressão regular). Nome fora da lista = cinza, bloqueado.</summary>
        public Regex AllowedNames;
        /// <summary>Padrões de nome que podem ter extensão normalmente protegida (ex.: thumbcache_*.db).</summary>
        public string[] AllowedProtectedNames;
        /// <summary>Verificação de conteúdo obrigatória (assinatura). Recebe os primeiros bytes.</summary>
        public Func<string, byte[], int, bool> ContentCheck;
        public string ContentCheckDescription;
        /// <summary>Se verdadeiro, arquivos com assinatura de formato importante são bloqueados.</summary>
        public bool BlockImportantSignatures = true;
        /// <summary>Retorna o motivo para bloquear a raiz inteira (ex.: aplicativo dono em execução).</summary>
        public Func<string, string> RootBlocker;
        public bool SkipHiddenSystemReadOnly = true;
    }

    public static class CleanupRules
    {
        public static readonly Regex ChromiumCacheNames = new Regex(@"^(index|the-real-index|data_\d{1,3}|f_[0-9a-f]{6}|[0-9a-f]{16}_[0-9s])$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static readonly Regex D3dNames = new Regex(@"\.(dxcache|idx|val)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static readonly Regex ThumbNames = new Regex(@"^thumbcache_[0-9a-z_]+\.db$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Regras embutidas, com as raízes reais deste PC.</summary>
        public static List<CleanupRule> BuiltIn()
        {
            return new List<CleanupRule>
            {
                TempRule(() => new[] { PathUtil.Temp }),
                D3dRule(() => new[] { Path.Combine(PathUtil.LocalAppData, "D3DSCache") }),
                ThumbRule(() => new[] { Path.Combine(PathUtil.LocalAppData, "Microsoft", "Windows", "Explorer") }),
                ChromiumRule(() => ChromiumCacheRoots(new[] { PathUtil.LocalAppData, PathUtil.RoamingAppData })),
            };
        }

        public static CleanupRule TempRule(Func<IEnumerable<string>> roots) => new CleanupRule
        {
            Id = "TEMP-7D",
            Name = "Arquivos temporários antigos do usuário",
            Description = "Arquivos na pasta temporária do usuário (%TEMP%) sem criação, modificação ou acesso há mais de 7 dias.",
            Evidence = "O próprio Windows registra o manipulador de limpeza \"Temporary Files\" para esta pasta, com LastAccess = 7 dias (chave VolumeCaches, verificada neste PC). A regra é mais conservadora: considera também criação e modificação, ignora arquivos em uso, ocultos, de sistema ou somente leitura, nomes iniciados por \"~\", extensões protegidas e arquivos cujo conteúdo tenha assinatura de documento, imagem, vídeo, banco de dados ou chave.",
            Regenerates = "Programas recriam seus temporários quando precisam.",
            Roots = roots,
            MinAge = TimeSpan.FromDays(7),
        };

        public static CleanupRule D3dRule(Func<IEnumerable<string>> roots) => new CleanupRule
        {
            Id = "D3DSCACHE",
            Name = "Cache de sombreadores do DirectX",
            Description = "Sombreadores compilados pelo DirectX (.dxcache, .idx, .val) em %LOCALAPPDATA%\\D3DSCache.",
            Evidence = "O Windows registra o manipulador oficial de limpeza \"D3D Shader Cache\" (chave VolumeCaches, verificada neste PC). Arquivos abertos por jogos ou aplicativos são ignorados.",
            Regenerates = "O DirectX recompila os sombreadores na próxima vez que forem usados (o primeiro carregamento de um jogo pode ficar mais lento).",
            Roots = roots,
            AllowedNames = D3dNames,
            // Os .dxcache são bancos SQLite por formato: exige essa assinatura neles e bloqueia formatos importantes nos demais.
            BlockImportantSignatures = false,
            ContentCheck = (name, head, n) => name.EndsWith(".dxcache", StringComparison.OrdinalIgnoreCase)
                ? FileSignatures.StartsWith(head, n, 0, System.Text.Encoding.ASCII.GetBytes("SQLite format 3"))
                : FileSignatures.Detect(head, n) == null,
            ContentCheckDescription = "assinatura esperada (SQLite nos .dxcache; nenhum formato de documento nos demais)",
        };

        public static CleanupRule ThumbRule(Func<IEnumerable<string>> roots) => new CleanupRule
        {
            Id = "THUMBCACHE",
            Name = "Cache de miniaturas do Explorador",
            Description = "Arquivos thumbcache_*.db, onde o Explorador guarda miniaturas de imagens e vídeos.",
            Evidence = "O Windows registra o manipulador oficial \"Thumbnail Cache\" (chave VolumeCaches, verificada neste PC). Cada arquivo precisa ter a assinatura de banco de miniaturas (CMMM no início, ou IMMM no índice). Em geral o Explorador mantém esses arquivos abertos e eles são ignorados.",
            Regenerates = "O Explorador recria as miniaturas ao abrir as pastas.",
            Roots = roots,
            Recursive = false,
            AllowedNames = ThumbNames,
            AllowedProtectedNames = new[] { "thumbcache_*.db" },
            ContentCheck = (name, head, n) => FileSignatures.StartsWith(head, n, 0, System.Text.Encoding.ASCII.GetBytes("CMMM")) || FileSignatures.StartsWith(head, n, 4, System.Text.Encoding.ASCII.GetBytes("IMMM")),
            ContentCheckDescription = "assinatura CMMM/IMMM",
            BlockImportantSignatures = false,
        };

        public static CleanupRule ChromiumRule(Func<IEnumerable<string>> roots) => new CleanupRule
        {
            Id = "CHROMIUM-CACHE",
            Name = "Caches de navegadores e aplicativos Chromium/Electron",
            Description = "Cache HTTP (Cache_Data), cache de código (Code Cache) e caches de GPU/sombreadores (GPUCache, DawnCache, GrShaderCache, ShaderCache) de perfis Chromium/Electron em AppData.",
            Evidence = "São caches do mecanismo Chromium: guardam cópias de recursos baixados e código compilado, que o navegador ou aplicativo recria automaticamente. A regra só atua em pastas dentro de um perfil Chromium reconhecido (com o arquivo \"Local State\"), só em nomes de arquivo do formato de cache do Chromium, e bloqueia o perfil inteiro se o aplicativo estiver aberto (arquivo lockfile em uso ou processo conhecido em execução). Senhas, histórico, cookies e dados de sites ficam em outras pastas e nunca são tocados.",
            Regenerates = "O navegador ou aplicativo baixa e recompila de novo o que precisar; as primeiras aberturas de páginas podem ficar mais lentas.",
            Roots = roots,
            AllowedNames = ChromiumCacheNames,
            RootBlocker = ChromiumRootBlocker,
        };

        static readonly string[] CacheFolderNames = { "Cache_Data", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache" };

        /// <summary>Encontra pastas de cache dentro de perfis Chromium/Electron (somente leitura, profundidade limitada).</summary>
        public static IEnumerable<string> ChromiumCacheRoots(IEnumerable<string> bases)
        {
            var found = new List<string>();
            foreach (var b in bases)
            {
                if (!Directory.Exists(b)) continue;
                var st = new Stack<KeyValuePair<string, int>>();
                st.Push(new KeyValuePair<string, int>(b, 0));
                while (st.Count > 0)
                {
                    var kv = st.Pop();
                    string[] subs;
                    try { subs = Directory.GetDirectories(kv.Key); } catch { continue; }
                    foreach (var s in subs)
                    {
                        FileAttributes a;
                        try { a = File.GetAttributes(s); } catch { continue; }
                        if ((a & FileAttributes.ReparsePoint) != 0) continue;
                        var name = Path.GetFileName(s);
                        if (CacheFolderNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            if (FindUserDataRoot(s) != null) found.Add(s);
                            continue;
                        }
                        if (ProtectionPolicy.ProtectedFolderNames.Contains(name)) continue;
                        if (kv.Value < 6) st.Push(new KeyValuePair<string, int>(s, kv.Value + 1));
                    }
                }
            }
            return found;
        }

        /// <summary>Pasta de dados do usuário Chromium/Electron (contém "Local State") acima da pasta de cache.</summary>
        public static string FindUserDataRoot(string cacheDir)
        {
            var d = Path.GetDirectoryName(cacheDir);
            for (int i = 0; i < 4 && d != null; i++)
            {
                if (File.Exists(Path.Combine(d, "Local State"))) return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }

        /// <summary>Executáveis conhecidos de aplicativos Chromium/Electron e o trecho do caminho do perfil.</summary>
        static readonly (string exe, string pathHint)[] KnownApps =
        {
            ("chrome", @"\Google\Chrome"), ("msedge", @"\Microsoft\Edge"), ("msedgewebview2", @"EBWebView"), ("brave", @"\BraveSoftware\"),
            ("vivaldi", @"\Vivaldi\"), ("opera", @"\Opera Software\"), ("Code", @"\Roaming\Code"), ("Cursor", @"\Roaming\Cursor"),
            ("claude", @"\Roaming\Claude"), ("Antigravity", @"\Roaming\Antigravity"), ("Discord", @"\Roaming\discord"), ("slack", @"\Roaming\Slack"),
            ("ms-teams", @"Teams"), ("Teams", @"\Roaming\Microsoft\Teams"), ("Spotify", @"\Spotify"), ("Figma", @"\Roaming\Figma"),
            ("Notion", @"\Roaming\Notion"), ("Obsidian", @"\Roaming\obsidian"), ("Postman", @"\Roaming\Postman"), ("GitHubDesktop", @"\Roaming\GitHub Desktop"),
            ("Signal", @"\Roaming\Signal"), ("WhatsApp", @"WhatsApp"), ("ChatGPT", @"ChatGPT"), ("Windsurf", @"\Roaming\Windsurf"), ("LM Studio", @"\Roaming\LM Studio"),
            ("GoogleDriveFS", @"\Google\DriveFS"),
        };

        public static string ChromiumRootBlocker(string cacheDir)
        {
            var ud = FindUserDataRoot(cacheDir);
            if (ud == null) return "Perfil Chromium não reconhecido (sem o arquivo \"Local State\")";
            var lockFile = Path.Combine(ud, "lockfile");
            if (File.Exists(lockFile))
            {
                try { using (new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                catch (IOException) { return "O aplicativo dono deste cache está aberto (lockfile em uso). Feche-o e analise de novo."; }
                catch (UnauthorizedAccessException) { return "Não foi possível verificar se o aplicativo está aberto (sem permissão no lockfile)."; }
            }
            foreach (var app in KnownApps)
            {
                if (ud.IndexOf(app.pathHint, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Process[] ps;
                try { ps = Process.GetProcessesByName(app.exe); } catch { ps = new Process[0]; }
                bool running = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                if (running) return "O aplicativo dono deste cache (" + app.exe + ".exe) está em execução. Feche-o e analise de novo.";
            }
            return null;
        }
    }
}
