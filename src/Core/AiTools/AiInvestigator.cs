using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.Core.AiTools
{
    public enum AiKind
    {
        Programa, Versoes, Modelos, CacheRegeneravel, Cache, Historico, Projetos, Configuracao, Logs, MidiaGerada, Ambiente, MaquinaVirtual, Extensoes, Desconhecido,
    }

    public static class AiKindInfo
    {
        public static string Name(AiKind k) => k switch
        {
            AiKind.Programa => "Programa e componentes",
            AiKind.Versoes => "Versões instaladas do programa",
            AiKind.Modelos => "Modelos de IA",
            AiKind.CacheRegeneravel => "Cache comprovadamente regenerável",
            AiKind.Cache => "Cache (regeneração não comprovada)",
            AiKind.Historico => "Históricos de conversas e sessões",
            AiKind.Projetos => "Projetos e áreas de trabalho",
            AiKind.Configuracao => "Configurações e credenciais",
            AiKind.Logs => "Logs e relatórios",
            AiKind.MidiaGerada => "Mídias e arquivos gerados",
            AiKind.Ambiente => "Ambientes, dependências e binários auxiliares",
            AiKind.MaquinaVirtual => "Máquina virtual ou sandbox",
            AiKind.Extensoes => "Extensões e plugins",
            _ => "Finalidade não identificada",
        };

        public static Risk RiskOf(AiKind k) => k switch
        {
            AiKind.CacheRegeneravel => Risk.Verde,
            AiKind.Cache or AiKind.Logs or AiKind.Versoes or AiKind.Ambiente or AiKind.Extensoes or AiKind.MaquinaVirtual => Risk.Amarelo,
            AiKind.Modelos or AiKind.MidiaGerada or AiKind.Projetos => Risk.Laranja,
            AiKind.Historico or AiKind.Configuracao or AiKind.Programa => Risk.Vermelho,
            _ => Risk.Cinza,
        };
    }

    public sealed class AiLocation
    {
        public string Path;
        public string Label;
        public AiKind Kind;
        public long Alloc, Logical;
        public int Files;
        public DateTime Modified;
        public string Note;
        public string Evidence;
        public string OfficialCleanup;
        public Risk Risk => AiKindInfo.RiskOf(Kind);
    }

    public sealed class AiTool
    {
        public string Id, Name, Vendor;
        public bool Detected;
        public List<string> Signals = new List<string>();
        public List<AiLocation> Locations = new List<AiLocation>();
        public bool Running;
        public long Total => Locations.Sum(l => l.Alloc);
        public long ByRisk(Risk r) => Locations.Where(l => l.Risk == r).Sum(l => l.Alloc);
    }

    /// <summary>Uma regra de subpasta: nome (ou curinga) → tipo de conteúdo.</summary>
    sealed class Sub
    {
        public string Name; public AiKind Kind; public string Note; public string Evidence; public string Cleanup;
        public Sub(string n, AiKind k, string note = null, string ev = null, string cleanup = null) { Name = n; Kind = k; Note = note; Evidence = ev; Cleanup = cleanup; }
    }

    sealed class ToolDef
    {
        public string Id, Name, Vendor;
        public string[] Processes = new string[0];
        public string[] UninstallNames = new string[0];
        public string[] PackagePrefixes = new string[0];
        public Func<IEnumerable<string>> Roots = () => new string[0];
        public List<Sub> Subs = new List<Sub>();
        public AiKind DefaultKind = AiKind.Desconhecido;
    }

    /// <summary>
    /// Investigação específica de ferramentas de IA e desenvolvimento. A detecção combina vários sinais
    /// (programas instalados no registro, pacotes MSIX, processos em execução, variáveis de ambiente de
    /// caminho e configurações), sem depender só de caminhos fixos. Nunca lê o conteúdo de conversas,
    /// sessões ou credenciais: só nomes, tamanhos e datas. Somente leitura.
    /// </summary>
    public sealed class AiInvestigator
    {
        static string U => PathUtil.UserProfile;
        static string L => PathUtil.LocalAppData;
        static string R => PathUtil.RoamingAppData;
        const string EvInf = "Inferido pelo nome e pela estrutura da pasta.";
        const string EvChromium = "Cache do mecanismo Chromium/Electron (coberto pela regra de Limpeza Segura CHROMIUM-CACHE, com o aplicativo fechado).";

        static readonly Sub[] ElectronSubs =
        {
            new Sub("Cache", AiKind.CacheRegeneravel, "Cache HTTP do aplicativo.", EvChromium),
            new Sub("Code Cache", AiKind.CacheRegeneravel, "Código JavaScript compilado.", EvChromium),
            new Sub("GPUCache", AiKind.CacheRegeneravel, "Sombreadores compilados.", EvChromium),
            new Sub("DawnCache", AiKind.CacheRegeneravel, null, EvChromium), new Sub("DawnGraphiteCache", AiKind.CacheRegeneravel, null, EvChromium),
            new Sub("DawnWebGPUCache", AiKind.CacheRegeneravel, null, EvChromium), new Sub("GrShaderCache", AiKind.CacheRegeneravel, null, EvChromium),
            new Sub("ShaderCache", AiKind.CacheRegeneravel, null, EvChromium),
            new Sub("Local Storage", AiKind.Historico, "Dados de sessão do aplicativo (podem incluir login e estado).", EvInf),
            new Sub("IndexedDB", AiKind.Historico, "Banco de dados local do aplicativo.", EvInf),
            new Sub("Session Storage", AiKind.Historico, "Estado da sessão.", EvInf),
            new Sub("WebStorage", AiKind.Historico, "Armazenamento web do aplicativo.", EvInf),
            new Sub("Partitions", AiKind.Historico, "Perfis web separados do aplicativo.", EvInf),
            new Sub("blob_storage", AiKind.Historico, null, EvInf),
            new Sub("Network", AiKind.Configuracao, "Cookies e estado de rede.", EvInf),
            new Sub("logs", AiKind.Logs, "Registros do aplicativo.", EvInf),
            new Sub("Crashpad", AiKind.Logs, "Relatórios de falha.", EvInf),
            new Sub("User", AiKind.Configuracao, "Configurações, atalhos e dados dos espaços de trabalho.", EvInf),
            new Sub("CachedData", AiKind.Cache, "Dados compilados pelo editor; o editor recria, mas isso não é documentado.", EvInf),
            new Sub("CachedExtensionVSIXs", AiKind.Cache, "Pacotes de extensões já baixados, guardados para reinstalação.", EvInf),
            new Sub("Service Worker", AiKind.Cache, "Dados de páginas web do aplicativo.", EvInf),
        };

        static List<ToolDef> Defs()
        {
            var hf = Env("HF_HOME") ?? Path.Combine(U, ".cache", "huggingface");
            var hub = Env("HF_HUB_CACHE") ?? Env("HUGGINGFACE_HUB_CACHE");
            var ollamaModels = Env("OLLAMA_MODELS") ?? Path.Combine(U, ".ollama", "models");
            var torch = Env("TORCH_HOME") ?? Path.Combine(U, ".cache", "torch");
            var list = new List<ToolDef>
            {
                new ToolDef
                {
                    Id = "claude-code", Name = "Claude Code", Vendor = "Anthropic", Processes = new[] { "claude" },
                    Roots = () => new[] { Path.Combine(U, ".claude"), Path.Combine(U, ".local", "share", "claude") },
                    Subs = new List<Sub>
                    {
                        new Sub("projects", AiKind.Historico, "Transcrições das conversas por projeto, guardadas em texto simples. O próprio Claude Code apaga as mais antigas que o período de cleanupPeriodDays (padrão: 30 dias); sessões usadas por último no Claude Desktop ou no Cowork ficam fora desse limite por padrão.", "Verificado: code.claude.com/docs/en/data-usage e /settings-reference (acesso em 26/11/2026).", "Ajuste \"cleanupPeriodDays\" no settings.json do Claude Code; o Sinais do PC não apaga conversas."),
                        new Sub("file-history", AiKind.Historico, "Cópias de arquivos editados, usadas para desfazer alterações.", EvInf),
                        new Sub("todos", AiKind.Historico, null, EvInf), new Sub("plans", AiKind.Historico, null, EvInf), new Sub("sessions", AiKind.Historico, null, EvInf),
                        new Sub("security", AiKind.Configuracao, "Dados de segurança do Claude Code.", EvInf),
                        new Sub("plugins", AiKind.Extensoes, "Plugins instalados; reinstaláveis pelo Claude Code.", EvInf),
                        new Sub("marketplaces", AiKind.Extensoes, null, EvInf),
                        new Sub("skills", AiKind.Configuracao, "Habilidades criadas ou instaladas por você.", EvInf),
                        new Sub("commands", AiKind.Configuracao, null, EvInf), new Sub("agents", AiKind.Configuracao, null, EvInf),
                        new Sub("shell-snapshots", AiKind.Cache, "Instantâneos do ambiente do terminal.", EvInf),
                        new Sub("debug", AiKind.Logs, null, EvInf), new Sub("logs", AiKind.Logs, null, EvInf),
                        new Sub("statsig", AiKind.Cache, null, EvInf), new Sub("cache", AiKind.Cache, null, EvInf),
                        new Sub("ide", AiKind.Configuracao, null, EvInf), new Sub("backups", AiKind.Configuracao, "Cópias de configuração.", EvInf),
                        new Sub("uploads", AiKind.MidiaGerada, "Arquivos enviados nas conversas.", EvInf),
                        new Sub("versions", AiKind.Versoes, "Versões instaladas do executável do Claude Code.", EvInf),
                        new Sub("*.json", AiKind.Configuracao, null, EvInf),
                    },
                    DefaultKind = AiKind.Configuracao,
                },
                new ToolDef
                {
                    Id = "claude-desktop", Name = "Claude para desktop", Vendor = "Anthropic", Processes = new[] { "claude" },
                    UninstallNames = new[] { "Claude" }, PackagePrefixes = new[] { "Claude_", "AnthropicPBC" },
                    Roots = () => new[] { Path.Combine(R, "Claude"), Path.Combine(L, "AnthropicClaude") }.Concat(Packages("Claude_", "AnthropicPBC")),
                    Subs = ElectronSubs.Concat(new[]
                    {
                        new Sub("vm_bundles", AiKind.MaquinaVirtual, "Imagens de máquina virtual usadas pelo aplicativo para executar tarefas isoladas.", EvInf),
                        new Sub("claude-code", AiKind.Programa, "Componente do Claude Code embutido no aplicativo.", EvInf),
                        new Sub("claude-code-vm", AiKind.MaquinaVirtual, null, EvInf),
                        new Sub("claude-code-sessions", AiKind.Historico, "Sessões do Claude Code iniciadas pelo aplicativo.", EvInf),
                        new Sub("local-agent-mode-sessions", AiKind.Historico, null, EvInf),
                        new Sub("Claude Extensions", AiKind.Extensoes, null, EvInf),
                        new Sub("*.json", AiKind.Configuracao, null, EvInf),
                    }).ToList(),
                    DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "chatgpt", Name = "ChatGPT para desktop", Vendor = "OpenAI", Processes = new[] { "ChatGPT" },
                    PackagePrefixes = new[] { "OpenAI.ChatGPT" }, Roots = () => Packages("OpenAI.ChatGPT"),
                    Subs = ElectronSubs.ToList(), DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "codex", Name = "OpenAI Codex", Vendor = "OpenAI", Processes = new[] { "codex", "Codex" },
                    PackagePrefixes = new[] { "OpenAI.Codex" },
                    Roots = () => new[] { Env("CODEX_HOME") ?? Path.Combine(U, ".codex") }.Concat(Packages("OpenAI.Codex")),
                    Subs = new List<Sub>
                    {
                        new Sub("sessions", AiKind.Historico, "Sessões e transcrições do Codex.", EvInf), new Sub("archived_sessions", AiKind.Historico, null, EvInf),
                        new Sub("history.jsonl", AiKind.Historico, null, EvInf),
                        new Sub("worktrees", AiKind.Projetos, "Cópias de trabalho de repositórios (podem ter alterações não publicadas).", EvInf),
                        new Sub("visualizations", AiKind.MidiaGerada, null, EvInf), new Sub("generated_images", AiKind.MidiaGerada, "Imagens geradas.", EvInf),
                        new Sub("plugins", AiKind.Extensoes, null, EvInf), new Sub("skills", AiKind.Configuracao, null, EvInf),
                        new Sub(".sandbox-bin", AiKind.Ambiente, null, EvInf), new Sub(".sandbox", AiKind.MaquinaVirtual, null, EvInf),
                        new Sub("packages", AiKind.Ambiente, null, EvInf), new Sub(".tmp", AiKind.Cache, null, EvInf), new Sub("cache", AiKind.Cache, null, EvInf),
                        new Sub("log", AiKind.Logs, null, EvInf), new Sub("logs", AiKind.Logs, null, EvInf),
                        new Sub("auth.json", AiKind.Configuracao, null, EvInf), new Sub("config.toml", AiKind.Configuracao, null, EvInf),
                    },
                    DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "gemini", Name = "Gemini CLI e Google Antigravity", Vendor = "Google", Processes = new[] { "Antigravity", "Antigravity IDE", "gemini" },
                    Roots = () => new[] { Path.Combine(U, ".gemini"), Path.Combine(R, "Antigravity"), Path.Combine(U, ".antigravity"), Path.Combine(L, "Programs", "antigravity"), Path.Combine(L, "Programs", "Antigravity IDE") },
                    Subs = ElectronSubs.Concat(new[]
                    {
                        new Sub("antigravity", AiKind.Historico, "Dados do Antigravity (conversas, artefatos e estado dos agentes).", EvInf),
                        new Sub("antigravity-ide", AiKind.Historico, null, EvInf), new Sub("antigravity-backup", AiKind.Configuracao, "Cópia de segurança de dados do Antigravity.", EvInf),
                        new Sub("antigravity-browser-profile", AiKind.Historico, "Perfil de navegador usado pelos agentes.", EvInf),
                        new Sub("history", AiKind.Historico, null, EvInf), new Sub("tmp", AiKind.Cache, null, EvInf), new Sub("bin", AiKind.Ambiente, null, EvInf),
                        new Sub("config", AiKind.Configuracao, null, EvInf), new Sub("extensions", AiKind.Extensoes, null, EvInf),
                        new Sub("resources", AiKind.Programa, null, EvInf),
                    }).ToList(),
                    DefaultKind = AiKind.Desconhecido,
                },
                Editor("cursor", "Cursor", "Anysphere", "Cursor", new[] { Path.Combine(R, "Cursor"), Path.Combine(U, ".cursor"), Path.Combine(L, "Programs", "cursor") }),
                Editor("vscode", "Visual Studio Code", "Microsoft", "Code", new[] { Path.Combine(R, "Code"), Path.Combine(U, ".vscode"), Path.Combine(L, "Programs", "Microsoft VS Code") }),
                Editor("windsurf", "Windsurf", "Codeium", "Windsurf", new[] { Path.Combine(R, "Windsurf"), Path.Combine(U, ".windsurf"), Path.Combine(L, "Programs", "Windsurf") }),
                new ToolDef
                {
                    Id = "ollama", Name = "Ollama", Vendor = "Ollama", Processes = new[] { "ollama", "ollama app" }, UninstallNames = new[] { "Ollama" },
                    Roots = () => new[] { Path.Combine(U, ".ollama"), ollamaModels, Path.Combine(L, "Programs", "Ollama"), Path.Combine(L, "Ollama") },
                    Subs = new List<Sub>
                    {
                        new Sub("models", AiKind.Modelos, "Modelos baixados (camadas em blobs e manifestos).", "Verificado: docs.ollama.com/faq e /cli (OLLAMA_MODELS, ollama rm), acesso em 26/11/2026.", "ollama list e ollama rm <modelo>"),
                        new Sub("blobs", AiKind.Modelos, null, null, "ollama rm <modelo>"), new Sub("manifests", AiKind.Modelos, null, null, "ollama rm <modelo>"),
                        new Sub("lib", AiKind.Programa, null, EvInf), new Sub("ollama.exe", AiKind.Programa), new Sub("*.log", AiKind.Logs), new Sub("id_ed25519", AiKind.Configuracao, "Chave da instalação.", EvInf),
                    },
                    DefaultKind = AiKind.Programa,
                },
                new ToolDef
                {
                    Id = "lmstudio", Name = "LM Studio", Vendor = "Element Labs", Processes = new[] { "LM Studio", "lms" }, UninstallNames = new[] { "LM Studio" },
                    Roots = () => new[] { Path.Combine(U, ".lmstudio"), Path.Combine(U, ".cache", "lm-studio"), Path.Combine(R, "LM Studio"), Path.Combine(L, "Programs", "LM Studio") }.Concat(LmStudioModelsDir()),
                    Subs = ElectronSubs.Concat(new[]
                    {
                        new Sub("models", AiKind.Modelos, "Modelos baixados.", EvInf, "Gerencie em LM Studio > Meus modelos."),
                        new Sub("conversations", AiKind.Historico, null, EvInf), new Sub("user-files", AiKind.Historico, null, EvInf),
                        new Sub("extensions", AiKind.Ambiente, "Motores de execução (runtimes) e extensões.", EvInf), new Sub(".internal", AiKind.Configuracao, null, EvInf),
                        new Sub("bin", AiKind.Ambiente, null, EvInf), new Sub("server-logs", AiKind.Logs, null, EvInf), new Sub("credentials", AiKind.Configuracao, null, EvInf),
                        new Sub("config-presets", AiKind.Configuracao, null, EvInf), new Sub("hub", AiKind.Configuracao, null, EvInf),
                    }).ToList(),
                    DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "huggingface", Name = "Cache do Hugging Face", Vendor = "Hugging Face",
                    Roots = () => new[] { hf, hub }.Where(x => x != null),
                    Subs = new List<Sub>
                    {
                        new Sub("hub", AiKind.Modelos, "Modelos e conjuntos de dados baixados por bibliotecas Python.", "Verificado: huggingface.co/docs/huggingface_hub (HF_HOME, HF_HUB_CACHE, hf cache), acesso em 26/11/2026.", "hf cache ls e hf cache rm <repositório> (CLI oficial do Hugging Face)"),
                        new Sub("datasets", AiKind.Modelos, null, null, "hf cache rm <repositório>"), new Sub("xet", AiKind.Cache, null, EvInf), new Sub("token", AiKind.Configuracao, "Token de acesso (o conteúdo nunca é lido).", EvInf),
                        new Sub("stored_tokens", AiKind.Configuracao, null, EvInf),
                    },
                    DefaultKind = AiKind.Modelos,
                },
                new ToolDef
                {
                    Id = "torch", Name = "Cache do PyTorch", Vendor = "PyTorch", Roots = () => new[] { torch },
                    Subs = new List<Sub> { new Sub("hub", AiKind.Modelos, "Modelos baixados pelo torch.hub.", EvInf) }, DefaultKind = AiKind.Modelos,
                },
                new ToolDef
                {
                    Id = "comfyui", Name = "ComfyUI e geradores de imagem/vídeo", Vendor = "Comunidade", Processes = new[] { "ComfyUI" },
                    Roots = () => FindByMarker(new[] { "ComfyUI", "stable-diffusion-webui", "Fooocus", "InvokeAI", "invokeai", "pinokio", "ComfyUI_windows_portable" }),
                    Subs = new List<Sub>
                    {
                        new Sub("models", AiKind.Modelos, "Checkpoints, LoRAs, VAEs e outros pesos.", EvInf), new Sub("output", AiKind.MidiaGerada, "Imagens e vídeos gerados.", EvInf),
                        new Sub("outputs", AiKind.MidiaGerada, null, EvInf), new Sub("input", AiKind.MidiaGerada, "Arquivos de entrada enviados por você.", EvInf),
                        new Sub("custom_nodes", AiKind.Extensoes, null, EvInf), new Sub("venv", AiKind.Ambiente, null, EvInf), new Sub(".venv", AiKind.Ambiente, null, EvInf),
                        new Sub("python_embeded", AiKind.Ambiente, null, EvInf), new Sub("temp", AiKind.Cache, null, EvInf), new Sub("user", AiKind.Configuracao, "Fluxos de trabalho e configurações salvos.", EvInf),
                    },
                    DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "docker", Name = "Docker Desktop", Vendor = "Docker", Processes = new[] { "Docker Desktop", "com.docker.backend" }, UninstallNames = new[] { "Docker Desktop" },
                    Roots = () => new[] { Path.Combine(L, "Docker"), Path.Combine(R, "Docker"), Path.Combine(PathUtil.ProgramData, "DockerDesktop"), DockerCustomDataFolder() }.Where(x => x != null),
                    Subs = new List<Sub>
                    {
                        new Sub("wsl", AiKind.MaquinaVirtual, "Discos virtuais com imagens, contêineres, volumes e cache de build.", EvInf, "docker system df (mostra o uso) e docker system prune (remove itens sem uso; revise antes)"),
                        new Sub("*.vhdx", AiKind.MaquinaVirtual, null, null, "docker system df / docker system prune"), new Sub("log", AiKind.Logs, null, EvInf),
                        new Sub("settings.json", AiKind.Configuracao), new Sub("settings-store.json", AiKind.Configuracao),
                    },
                    DefaultKind = AiKind.Desconhecido,
                },
                new ToolDef
                {
                    Id = "wsl", Name = "WSL (Linux no Windows)", Vendor = "Microsoft", Processes = new[] { "wslservice", "vmmemWSL" },
                    Roots = () => WslDistros(),
                    Subs = new List<Sub> { new Sub("*.vhdx", AiKind.MaquinaVirtual, "Disco virtual da distribuição; contém os arquivos Linux. O arquivo não encolhe sozinho quando você apaga coisas dentro do Linux.", EvInf, "Dentro do Linux: limpe o que não usa. Fora: wsl --manage <distro> --set-sparse true (ver documentação da Microsoft)") },
                    DefaultKind = AiKind.MaquinaVirtual,
                },
            };
            return list;
        }

        static ToolDef Editor(string id, string name, string vendor, string exe, string[] roots) => new ToolDef
        {
            Id = id, Name = name, Vendor = vendor, Processes = new[] { exe }, UninstallNames = new[] { name },
            Roots = () => roots,
            Subs = ElectronSubs.Concat(new[]
            {
                new Sub("extensions", AiKind.Extensoes, "Extensões instaladas (reinstaláveis pelo editor).", EvInf),
                new Sub("workspaceStorage", AiKind.Historico, "Estado dos espaços de trabalho, incluindo históricos de chat de IA.", EvInf),
                new Sub("globalStorage", AiKind.Historico, null, EvInf), new Sub("History", AiKind.Historico, "Histórico local de edições.", EvInf),
                new Sub("agentSessionData", AiKind.Historico, null, EvInf), new Sub("clp", AiKind.Cache, null, EvInf),
                new Sub("bin", AiKind.Programa), new Sub("resources", AiKind.Programa),
            }).ToList(),
            DefaultKind = AiKind.Desconhecido,
        };

        /// <summary>Lê só variáveis de CAMINHO conhecidas. Valores de tokens nunca são lidos.</summary>
        static string Env(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(v) || v.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            try { return Path.IsPathRooted(v) ? PathUtil.Normalize(v) : null; } catch { return null; }
        }

        static IEnumerable<string> Packages(params string[] prefixes)
        {
            var dir = Path.Combine(L, "Packages");
            if (!Directory.Exists(dir)) return new string[0];
            try { return Directory.GetDirectories(dir).Where(d => prefixes.Any(p => Path.GetFileName(d).StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList(); }
            catch { return new string[0]; }
        }

        static IEnumerable<string> LmStudioModelsDir()
        {
            // O LM Studio permite escolher a pasta de modelos; o caminho fica nas configurações dele.
            foreach (var f in new[] { Path.Combine(U, ".lmstudio", "settings.json"), Path.Combine(U, ".cache", "lm-studio", "settings.json") })
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    var d = Json.ParseObject(File.ReadAllText(f));
                    var p = d.Str("downloadsFolder");
                    if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return new[] { p };
                }
                catch { }
            }
            return new string[0];
        }

        static string DockerCustomDataFolder()
        {
            foreach (var f in new[] { Path.Combine(R, "Docker", "settings-store.json"), Path.Combine(R, "Docker", "settings.json") })
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    var d = Json.ParseObject(File.ReadAllText(f));
                    var p = d.Str("CustomWslDistroDir") ?? d.Str("customWslDistroDir") ?? d.Str("dataFolder");
                    if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        /// <summary>Distribuições WSL registradas (leitura do registro do usuário; nada é alterado).</summary>
        static IEnumerable<string> WslDistros()
        {
            var list = new List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"))
                {
                    if (k != null)
                        foreach (var sub in k.GetSubKeyNames())
                            using (var d = k.OpenSubKey(sub))
                            {
                                var bp = d?.GetValue("BasePath") as string;
                                if (!string.IsNullOrEmpty(bp)) list.Add(Core.Native.Win32.StripLongPath(bp));
                            }
                }
            }
            catch { }
            return list;
        }

        static IEnumerable<string> FindByMarker(string[] names)
        {
            var bases = new[] { U, Path.Combine(U, "Documents"), Path.Combine(U, "Desktop"), Path.Combine(U, "Downloads"), @"C:\", @"C:\AI", @"C:\IA", @"C:\PROJETOS" };
            var found = new List<string>();
            foreach (var b in bases.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(b)) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(b); } catch { continue; }
                foreach (var s in subs)
                {
                    var n = Path.GetFileName(s);
                    if (names.Any(x => n.Equals(x, StringComparison.OrdinalIgnoreCase))) found.Add(s);
                    else if (b.Length <= 3 || b.EndsWith("PROJETOS", StringComparison.OrdinalIgnoreCase))
                        try { found.AddRange(Directory.GetDirectories(s).Where(x => names.Any(y => Path.GetFileName(x).Equals(y, StringComparison.OrdinalIgnoreCase)))); } catch { }
                }
            }
            return found;
        }

        /// <summary>Nomes dos programas instalados (registro Uninstall, somente leitura).</summary>
        public static HashSet<string> InstalledPrograms()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    try
                    {
                        using (var k = hive.OpenSubKey(path))
                        {
                            if (k == null) continue;
                            foreach (var s in k.GetSubKeyNames())
                                using (var e = k.OpenSubKey(s)) { var n = e?.GetValue("DisplayName") as string; if (!string.IsNullOrEmpty(n)) set.Add(n); }
                        }
                    }
                    catch { }
                }
            return set;
        }

        public List<AiTool> Investigate(IProgress<string> progress = null, CancellationToken ct = default)
        {
            var installed = InstalledPrograms();
            var running = new HashSet<string>(Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } finally { p.Dispose(); } }), StringComparer.OrdinalIgnoreCase);
            var tools = new List<AiTool>();
            var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in Defs())
            {
                if (ct.IsCancellationRequested) break;
                var t = new AiTool { Id = def.Id, Name = def.Name, Vendor = def.Vendor };
                foreach (var u in def.UninstallNames) if (installed.Any(i => i.IndexOf(u, StringComparison.OrdinalIgnoreCase) >= 0)) t.Signals.Add("Programa instalado: " + installed.First(i => i.IndexOf(u, StringComparison.OrdinalIgnoreCase) >= 0));
                foreach (var p in def.Processes) if (running.Contains(p)) { t.Running = true; t.Signals.Add("Em execução: " + p + ".exe"); }
                List<string> roots;
                try { roots = def.Roots().Where(r => !string.IsNullOrWhiteSpace(r)).Select(PathUtil.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
                catch { roots = new List<string>(); }
                foreach (var root in roots)
                {
                    if (!Directory.Exists(root) || !seenRoots.Add(root)) continue;
                    t.Signals.Add("Pasta encontrada: " + root);
                    progress?.Report(def.Name + ": " + root);
                    try { Measure(def, root, t, ct); } catch (Exception ex) { AppLog.Error("ia", ex); }
                }
                t.Detected = t.Locations.Count > 0 || t.Signals.Any(s => s.StartsWith("Programa instalado"));
                if (t.Detected) tools.Add(t);
            }
            return tools.OrderByDescending(x => x.Total).ToList();
        }

        void Measure(ToolDef def, string root, AiTool t, CancellationToken ct)
        {
            var opt = new ScanOptions { Workers = 2, Background = true, KeepDirThreshold = 0, BigFileThreshold = 1L << 20 };
            var r = new VolumeScanner(opt).Scan(root, null, ct);
            if (r.Cancelled) return;
            // Cada subpasta direta vira um item; arquivos soltos da raiz são agrupados por regra.
            foreach (var c in r.Root.Children)
            {
                var sub = Match(def, c.Name, true);
                t.Locations.Add(new AiLocation
                {
                    Path = c.FullPath, Label = c.Name, Kind = sub?.Kind ?? def.DefaultKind, Alloc = c.Alloc, Logical = c.Logical, Files = c.FileCount,
                    Modified = c.ModifiedDate, Note = sub?.Note, Evidence = sub?.Evidence ?? (sub == null ? "Subpasta sem regra conhecida." : null), OfficialCleanup = sub?.Cleanup,
                });
            }
            if (r.Root.SmallDirs > 0)
                t.Locations.Add(new AiLocation { Path = root, Label = r.Root.SmallDirs + " subpastas pequenas", Kind = def.DefaultKind, Alloc = r.Root.SmallDirsAlloc, Logical = r.Root.SmallDirsLogical, Note = "Agrupadas por serem pequenas." });
            if (r.Root.OwnFiles > 0)
            {
                // Arquivos grandes da raiz que casam com uma regra (ex.: ext4.vhdx) aparecem individualmente.
                long rest = r.Root.OwnAlloc; int restFiles = r.Root.OwnFiles;
                foreach (var f in r.Root.Files)
                {
                    var sub = Match(def, f.Name, false);
                    if (sub == null) continue;
                    t.Locations.Add(new AiLocation { Path = f.FullPath, Label = f.Name, Kind = sub.Kind, Alloc = f.Alloc, Logical = f.Logical, Files = 1, Modified = f.ModifiedDate, Note = sub.Note, Evidence = sub.Evidence, OfficialCleanup = sub.Cleanup });
                    rest -= f.Alloc; restFiles--;
                }
                if (rest > 0) t.Locations.Add(new AiLocation { Path = root, Label = restFiles + " arquivo(s) na raiz", Kind = def.DefaultKind, Alloc = rest, Files = restFiles, Note = "Arquivos soltos na pasta principal da ferramenta." });
            }
        }

        static Sub Match(ToolDef def, string name, bool isDir)
        {
            foreach (var s in def.Subs)
            {
                if (s.Name.StartsWith("*"))
                {
                    if (!isDir && name.EndsWith(s.Name.Substring(1), StringComparison.OrdinalIgnoreCase)) return s;
                }
                else if (s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return null;
        }
    }
}
