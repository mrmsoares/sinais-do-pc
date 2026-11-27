using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.Core.Storage
{
    /// <summary>
    /// Base de conhecimento sobre locais do Windows e de aplicativos.
    ///
    /// Cada regra informa a evidência que a sustenta. "Verificado neste PC" significa que o próprio
    /// Windows registra um manipulador oficial de limpeza para o local (chave do registro
    /// HKLM\...\Explorer\VolumeCaches, lida em modo somente leitura). "Inferido" significa que a
    /// finalidade foi deduzida do nome e da estrutura e não autoriza nenhuma limpeza.
    /// </summary>
    public static class KnowledgeBase
    {
        public const string EvWinCleanup = "Verificado: o Windows registra um manipulador oficial de limpeza para este local (VolumeCaches).";
        public const string EvKnownFolder = "Pasta conhecida do Windows (SHGetKnownFolderPath).";
        public const string EvWindowsLayout = "Local padrão de instalação do Windows.";
        public const string EvInferred = "Inferido pelo nome e pela estrutura da pasta; não confirmado em documentação.";
        public const string EvAppLayout = "Local padrão do aplicativo; finalidade das subpastas inferida pela estrutura.";
        public const string EvChromium = "Estrutura de perfil do Chromium/Electron (cache HTTP, cache de código e de GPU recriados automaticamente pelo navegador ou aplicativo).";
        public const string EvUser = "Protegido por você na lista permanente de proteção.";

        public const string ActWindowsTool = "Usar a ferramenta do Windows: Configurações > Sistema > Armazenamento > Arquivos temporários (ou Limpeza de Disco).";
        public const string ActNone = "Nenhuma ação recomendada.";
        public const string ActReview = "Revise manualmente. O Sinais do PC não apaga estes itens.";
        public const string ActTransfer = "Pode ser organizado ou transferido para a nuvem pelo assistente de migração (nunca entra na limpeza).";
        public const string ActUninstall = "Se não usar mais o programa, desinstale pelo Windows (Configurações > Aplicativos).";

        static Dictionary<string, string> _tokens;

        public static Dictionary<string, string> Tokens
        {
            get
            {
                if (_tokens != null) return _tokens;
                var t = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                void Put(string k, string v) { if (!string.IsNullOrWhiteSpace(v)) t[k] = PathUtil.Normalize(v); }
                Put("WINDIR", PathUtil.WindowsDir);
                Put("SYSDRIVE", Environment.GetEnvironmentVariable("SystemDrive") ?? "C:");
                Put("PF", PathUtil.ProgramFiles);
                Put("PF86", PathUtil.ProgramFilesX86);
                Put("PD", PathUtil.ProgramData);
                Put("LAD", PathUtil.LocalAppData);
                Put("RAD", PathUtil.RoamingAppData);
                Put("UP", PathUtil.UserProfile);
                Put("LOW", Path.Combine(PathUtil.UserProfile, "AppData", "LocalLow"));
                Put("TEMP", PathUtil.Temp);
                Put("USERS", Path.GetDirectoryName(PathUtil.UserProfile));
                Put("PUBLIC", Environment.GetEnvironmentVariable("PUBLIC"));
                Put("DOCS", Win32.KnownFolder(Win32.FOLDERID_Documents));
                Put("PICS", Win32.KnownFolder(Win32.FOLDERID_Pictures));
                Put("VIDS", Win32.KnownFolder(Win32.FOLDERID_Videos));
                Put("MUSIC", Win32.KnownFolder(Win32.FOLDERID_Music));
                Put("DESK", Win32.KnownFolder(Win32.FOLDERID_Desktop));
                Put("DL", Win32.KnownFolder(Win32.FOLDERID_Downloads));
                Put("SAVEDGAMES", Win32.KnownFolder(Win32.FOLDERID_SavedGames));
                Put("ONEDRIVE", Environment.GetEnvironmentVariable("OneDrive"));
                Put("ONEDRIVEBIZ", Environment.GetEnvironmentVariable("OneDriveCommercial"));
                return _tokens = t;
            }
        }

        /// <summary>Resolve marcadores; devolve null se algum marcador não existir neste PC.</summary>
        public static string Resolve(string pattern, string volumeRoot)
        {
            if (pattern == null) return null;
            string p = pattern;
            if (p.Contains("{ROOT}"))
            {
                if (volumeRoot == null) return null;
                p = p.Replace("{ROOT}", volumeRoot.Substring(0, 2));
            }
            while (true)
            {
                int a = p.IndexOf('{');
                if (a < 0) break;
                int b = p.IndexOf('}', a);
                var key = p.Substring(a + 1, b - a - 1);
                string v;
                if (!Tokens.TryGetValue(key, out v)) return null;
                p = p.Substring(0, a) + v + p.Substring(b + 1);
            }
            return p;
        }

        static KnownLocation L(string id, string pattern, Category c, Risk r, string label, string purpose, string action, string evidence, string app = null, bool inherit = true, string cleanup = null, bool transfer = false, bool strict = false)
            => new KnownLocation { Id = id, Pattern = pattern, Category = c, Risk = r, Label = label, Purpose = purpose, Action = action, Evidence = evidence, App = app, Inherit = inherit, CleanupRuleId = cleanup, Transferable = transfer, Strict = strict };

        static KnownLocation F(string id, string pattern, string file, Category c, Risk r, string label, string purpose, string action, string evidence, string app = null)
            => new KnownLocation { Id = id, Pattern = pattern, FileNameOrExt = file, Category = c, Risk = r, Label = label, Purpose = purpose, Action = action, Evidence = evidence, App = app, Inherit = false };

        static KnownLocation N(string id, string name, Category c, Risk r, string label, string purpose, string action, string evidence, string app = null, string cleanup = null, params string[] onlyUnder)
            => new KnownLocation { Id = id, AnyFolderNamed = name, Category = c, Risk = r, Label = label, Purpose = purpose, Action = action, Evidence = evidence, App = app, CleanupRuleId = cleanup, OnlyUnder = onlyUnder.Length > 0 ? onlyUnder : null };

        static KnownLocation X(string id, string ext, Category c, Risk r, string label, string purpose, string action)
            => new KnownLocation { Id = id, FileNameOrExt = ext, Category = c, Risk = r, Label = label, Purpose = purpose, Action = action, Evidence = EvInferred, Inherit = false };

        /// <summary>Regras embutidas. Regras dinâmicas (Steam, Google Drive, proteção do usuário) são acrescentadas por quem chama.</summary>
        public static List<KnownLocation> BuiltIn()
        {
            var l = new List<KnownLocation>
            {
                // ---------------- Windows ----------------
                L("win", "{WINDIR}", Category.SistemaWindows, Risk.Vermelho, "Windows", "Arquivos do sistema operacional.", "Gerenciado pelo Windows. " + ActWindowsTool, EvWindowsLayout, "Windows"),
                L("win.winsxs", "{WINDIR}\\WinSxS", Category.SistemaWindows, Risk.Vermelho, "Repositório de componentes (WinSxS)", "Componentes do Windows usados por atualizações e recursos. Muitos arquivos são hard links compartilhados com System32 e foram contados uma única vez.", "Só pelas ferramentas do Windows (Limpeza de Disco, opção de limpar arquivos do sistema; manipulador \"Update Cleanup\"). Nunca apagar manualmente.", EvWindowsLayout, "Windows", strict: true),
                L("win.sd", "{WINDIR}\\SoftwareDistribution", Category.AtualizacoesWindows, Risk.Amarelo, "Windows Update", "Banco de dados e arquivos de trabalho do Windows Update.", ActWindowsTool, EvWindowsLayout, "Windows Update"),
                L("win.sd.dl", "{WINDIR}\\SoftwareDistribution\\Download", Category.AtualizacoesWindows, Risk.Amarelo, "Downloads do Windows Update", "Pacotes baixados pelo Windows Update.", ActWindowsTool + " O Sinais do PC não para serviços do Windows.", EvWindowsLayout, "Windows Update"),
                L("win.do", "{WINDIR}\\ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization", Category.AtualizacoesWindows, Risk.Amarelo, "Otimização de Entrega", "Cache de atualizações compartilhado pela Otimização de Entrega do Windows.", ActWindowsTool + " (manipulador do Windows \"Delivery Optimization Files\").", EvWinCleanup, "Windows Update"),
                L("win.installer", "{WINDIR}\\Installer", Category.ProgramasInstalados, Risk.Vermelho, "Windows Installer", "Cópias de pacotes .msi/.msp necessárias para reparar, atualizar e desinstalar programas.", "Nunca apagar manualmente: programas podem deixar de atualizar ou desinstalar.", EvWindowsLayout, "Windows Installer", strict: true),
                L("win.temp", "{WINDIR}\\Temp", Category.TemporariosCaches, Risk.Amarelo, "Temporários do Windows", "Arquivos temporários do sistema (exige privilégios de administrador).", ActWindowsTool, EvWinCleanup, "Windows"),
                L("win.systemp", "{WINDIR}\\SystemTemp", Category.TemporariosCaches, Risk.Amarelo, "Temporários do sistema", "Arquivos temporários de serviços do sistema.", ActWindowsTool, EvWinCleanup, "Windows"),
                L("win.logs", "{WINDIR}\\Logs", Category.LogsRelatorios, Risk.Amarelo, "Logs do Windows", "Registros de instalação, atualização e manutenção.", ActWindowsTool, EvWinCleanup, "Windows"),
                L("win.logfiles", "{WINDIR}\\System32\\LogFiles", Category.LogsRelatorios, Risk.Amarelo, "Logs de serviços", "Registros de serviços do Windows.", ActWindowsTool, EvWinCleanup, "Windows"),
                L("win.minidump", "{WINDIR}\\Minidump", Category.LogsRelatorios, Risk.Amarelo, "Minidespejos de falhas", "Pequenos despejos de memória gravados após telas azuis; úteis para diagnosticar falhas.", ActWindowsTool + " (manipulador do Windows \"System error minidump files\").", EvWinCleanup, "Windows"),
                L("win.lkr", "{WINDIR}\\LiveKernelReports", Category.LogsRelatorios, Risk.Amarelo, "Relatórios de kernel", "Despejos gerados quando um driver ou componente do kernel trava sem tela azul.", ActReview, EvInferred, "Windows"),
                F("win.memdmp", "{WINDIR}", "MEMORY.DMP", Category.LogsRelatorios, Risk.Amarelo, "Despejo de memória completo", "Despejo gravado após uma tela azul; útil para diagnóstico.", ActWindowsTool + " (manipulador do Windows \"System error memory dump files\").", EvWinCleanup, "Windows"),
                L("win.driverstore", "{WINDIR}\\System32\\DriverStore", Category.SistemaWindows, Risk.Vermelho, "Repositório de drivers", "Pacotes de drivers instalados e versões anteriores.", "Só pelas ferramentas do Windows (manipulador \"Device Driver Packages\").", EvWinCleanup, "Windows", strict: true),
                L("win.prefetch", "{WINDIR}\\Prefetch", Category.SistemaWindows, Risk.Amarelo, "Prefetch", "Dados que o Windows usa para acelerar a abertura de programas.", ActNone, EvWindowsLayout, "Windows"),
                L("win.old", "{SYSDRIVE}\\Windows.old", Category.AtualizacoesWindows, Risk.Amarelo, "Instalação anterior do Windows", "Cópia da versão anterior do Windows, que permite voltar atrás após uma atualização.", ActWindowsTool + " (manipulador do Windows \"Previous Installations\").", EvWinCleanup, "Windows"),
                L("win.bt", "{SYSDRIVE}\\$WINDOWS.~BT", Category.AtualizacoesWindows, Risk.Amarelo, "Arquivos de instalação do Windows", "Arquivos temporários usados por atualizações de versão do Windows.", ActWindowsTool, EvInferred, "Windows"),
                L("win.ws", "{SYSDRIVE}\\$Windows.~WS", Category.AtualizacoesWindows, Risk.Amarelo, "Arquivos de instalação do Windows", "Arquivos temporários usados por atualizações de versão do Windows.", ActWindowsTool, EvInferred, "Windows"),
                L("win.esd", "{SYSDRIVE}\\ESD", Category.AtualizacoesWindows, Risk.Amarelo, "Arquivos ESD do Windows", "Imagens de instalação do Windows.", ActWindowsTool, EvInferred, "Windows"),
                L("win.sysreset", "{SYSDRIVE}\\$SysReset", Category.LogsRelatorios, Risk.Amarelo, "Logs de redefinição", "Registros de uma redefinição do Windows.", ActWindowsTool, EvInferred, "Windows"),
                L("win.recovery", "{SYSDRIVE}\\Recovery", Category.Restauracao, Risk.Vermelho, "Ambiente de recuperação", "Arquivos do ambiente de recuperação do Windows.", ActNone, EvWindowsLayout, "Windows"),
                L("win.svi", "{ROOT}\\System Volume Information", Category.Restauracao, Risk.Vermelho, "System Volume Information", "Pasta restrita do sistema. Costuma guardar pontos de restauração e cópias de sombra, mas seu conteúdo não pode ser lido sem privilégios de administrador.", "Ajuste o espaço dos pontos de restauração em Proteção do Sistema (sysdm.cpl).", EvWindowsLayout, "Windows", strict: true),
                L("win.recycle", "{ROOT}\\$Recycle.Bin", Category.Lixeira, Risk.Laranja, "Lixeira", "Itens excluídos que ainda podem ser restaurados. Mover para a Lixeira não libera espaço.", "Revise e esvazie pela própria Lixeira do Windows.", EvWindowsLayout, "Windows"),
                F("win.pagefile", "{ROOT}", "pagefile.sys", Category.MemoriaVirtual, Risk.Vermelho, "Arquivo de paginação", "Memória virtual do Windows.", "Tamanho ajustável em Sistema > Configurações avançadas > Desempenho > Memória virtual.", EvWindowsLayout, "Windows"),
                F("win.hiberfil", "{ROOT}", "hiberfil.sys", Category.MemoriaVirtual, Risk.Vermelho, "Arquivo de hibernação", "Usado pela hibernação e pela Inicialização Rápida.", "Desativar a hibernação (powercfg /hibernate off, como administrador) remove o arquivo e desliga a Inicialização Rápida. O Sinais do PC não altera essa configuração.", EvWindowsLayout, "Windows"),
                F("win.swapfile", "{ROOT}", "swapfile.sys", Category.MemoriaVirtual, Risk.Vermelho, "Arquivo de troca", "Arquivo de troca usado por aplicativos modernos do Windows.", ActNone, EvWindowsLayout, "Windows"),
                F("win.dumpstack", "{ROOT}", "DumpStack.log.tmp", Category.SistemaWindows, Risk.Vermelho, "Log de despejo", "Arquivo do mecanismo de despejo de falhas do Windows.", ActNone, EvWindowsLayout, "Windows"),

                // ---------------- ProgramData ----------------
                L("pd", "{PD}", Category.DadosDeProgramas, Risk.Amarelo, "ProgramData", "Dados compartilhados de programas e serviços.", ActReview, EvKnownFolder),
                L("pd.wer", "{PD}\\Microsoft\\Windows\\WER", Category.LogsRelatorios, Risk.Amarelo, "Relatórios de erros do Windows", "Relatórios de falhas enviados ou aguardando envio.", ActWindowsTool + " (manipulador do Windows \"Windows Error Reporting Files\").", EvWinCleanup, "Windows"),
                L("pd.defender", "{PD}\\Microsoft\\Windows Defender", Category.SistemaWindows, Risk.Vermelho, "Microsoft Defender", "Definições e dados do antivírus.", ActNone, EvWindowsLayout, "Microsoft Defender", strict: true),
                L("pd.pkgcache", "{PD}\\Package Cache", Category.ProgramasInstalados, Risk.Vermelho, "Package Cache", "Pacotes de instalação guardados para reparar ou desinstalar programas (Visual Studio, Visual C++ e outros).", "Não apagar manualmente.", EvInferred, strict: true),
                L("pd.diag", "{PD}\\Microsoft\\Diagnosis", Category.LogsRelatorios, Risk.Amarelo, "Diagnóstico do Windows", "Dados de diagnóstico e telemetria.", ActWindowsTool, EvWinCleanup, "Windows"),
                L("pd.docker", "{PD}\\DockerDesktop", Category.Virtualizacao, Risk.Laranja, "Docker Desktop", "Dados do Docker Desktop.", "Gerencie pelo Docker (docker system df).", EvAppLayout, "Docker"),

                // ---------------- Programas ----------------
                L("pf", "{PF}", Category.ProgramasInstalados, Risk.Vermelho, "Program Files", "Programas instalados.", ActUninstall, EvKnownFolder),
                L("pf86", "{PF86}", Category.ProgramasInstalados, Risk.Vermelho, "Program Files (x86)", "Programas de 32 bits instalados.", ActUninstall, EvKnownFolder),
                L("pf.windowsapps", "{PF}\\WindowsApps", Category.ProgramasInstalados, Risk.Vermelho, "Aplicativos da Microsoft Store", "Pacotes de aplicativos da Store e MSIX (acesso restrito).", ActUninstall, EvWindowsLayout),
                L("lad.programs", "{LAD}\\Programs", Category.ProgramasInstalados, Risk.Vermelho, "Programas do usuário", "Programas instalados só para este usuário.", ActUninstall, EvInferred),

                // ---------------- Jogos ----------------
                L("game.steam", "{PF86}\\Steam\\steamapps", Category.Jogos, Risk.Laranja, "Biblioteca Steam", "Jogos instalados pelo Steam.", "Desinstale ou mova jogos pelo próprio Steam (Configurações > Armazenamento).", EvAppLayout, "Steam"),
                L("game.steam64", "{PF}\\Steam\\steamapps", Category.Jogos, Risk.Laranja, "Biblioteca Steam", "Jogos instalados pelo Steam.", "Desinstale ou mova jogos pelo próprio Steam.", EvAppLayout, "Steam"),
                L("game.steam.shader", "{PF86}\\Steam\\steamapps\\shadercache", Category.Jogos, Risk.Amarelo, "Cache de sombreadores do Steam", "Sombreadores pré-compilados dos jogos.", "Gerencie pelo Steam.", EvInferred, "Steam"),
                L("game.steam.dl", "{PF86}\\Steam\\steamapps\\downloading", Category.Jogos, Risk.Amarelo, "Downloads do Steam", "Atualizações e jogos em download.", "Gerencie pelo Steam.", EvInferred, "Steam"),
                L("game.epic", "{PF}\\Epic Games", Category.Jogos, Risk.Laranja, "Epic Games", "Jogos instalados pela Epic Games Store.", "Desinstale pela Epic Games Store.", EvAppLayout, "Epic Games"),
                L("game.epic86", "{PF86}\\Epic Games", Category.Jogos, Risk.Laranja, "Epic Games", "Inicializador e jogos da Epic Games.", "Desinstale pela Epic Games Store.", EvAppLayout, "Epic Games"),
                L("game.xbox", "{ROOT}\\XboxGames", Category.Jogos, Risk.Laranja, "Jogos Xbox", "Jogos instalados pelo aplicativo Xbox.", "Desinstale pelo aplicativo Xbox.", EvAppLayout, "Xbox"),
                L("game.ea", "{PF}\\EA Games", Category.Jogos, Risk.Laranja, "EA Games", "Jogos da EA.", "Desinstale pelo aplicativo EA.", EvAppLayout, "EA"),
                L("game.riot", "{ROOT}\\Riot Games", Category.Jogos, Risk.Laranja, "Riot Games", "Jogos da Riot.", "Desinstale pelo Windows.", EvAppLayout, "Riot"),
                L("game.gog", "{PF86}\\GOG Galaxy\\Games", Category.Jogos, Risk.Laranja, "GOG Galaxy", "Jogos da GOG.", "Desinstale pelo GOG Galaxy.", EvAppLayout, "GOG"),
                L("game.saves", "{SAVEDGAMES}", Category.Jogos, Risk.Vermelho, "Jogos salvos", "Saves e progresso de jogos.", ActNone, EvKnownFolder, strict: true),
                L("game.mygames", "{DOCS}\\My Games", Category.Jogos, Risk.Vermelho, "Saves de jogos", "Saves e configurações de jogos.", ActNone, EvInferred, strict: true),

                // ---------------- Usuário ----------------
                L("users", "{USERS}", Category.DadosPessoais, Risk.Laranja, "Perfis de usuários", "Pastas pessoais das contas deste computador.", ActReview, EvWindowsLayout),
                L("up", "{UP}", Category.DadosPessoais, Risk.Laranja, "Sua pasta pessoal", "Arquivos e configurações da sua conta.", ActReview, EvKnownFolder),
                L("up.docs", "{DOCS}", Category.DadosPessoais, Risk.Laranja, "Documentos", "Seus documentos.", ActTransfer, EvKnownFolder, transfer: true),
                L("up.pics", "{PICS}", Category.DadosPessoais, Risk.Laranja, "Imagens", "Suas fotos e imagens.", ActTransfer, EvKnownFolder, transfer: true),
                L("up.vids", "{VIDS}", Category.DadosPessoais, Risk.Laranja, "Vídeos", "Seus vídeos.", ActTransfer, EvKnownFolder, transfer: true),
                L("up.music", "{MUSIC}", Category.DadosPessoais, Risk.Laranja, "Músicas", "Seus áudios e músicas.", ActTransfer, EvKnownFolder, transfer: true),
                L("up.desk", "{DESK}", Category.DadosPessoais, Risk.Laranja, "Área de Trabalho", "Arquivos da Área de Trabalho.", ActTransfer, EvKnownFolder, transfer: true),
                L("up.dl", "{DL}", Category.DadosPessoais, Risk.Laranja, "Downloads", "Arquivos baixados. Podem incluir instaladores antigos, mas só você sabe o que ainda é necessário.", ActReview + " " + ActTransfer, EvKnownFolder, transfer: true),
                L("up.onedrive", "{ONEDRIVE}", Category.Nuvem, Risk.Laranja, "OneDrive", "Pasta sincronizada com o OneDrive.", "Use \"Liberar espaço\" do próprio OneDrive para deixar arquivos só na nuvem.", EvInferred, "OneDrive"),
                L("up.onedrivebiz", "{ONEDRIVEBIZ}", Category.Nuvem, Risk.Laranja, "OneDrive corporativo", "Pasta sincronizada com o OneDrive corporativo.", "Use \"Liberar espaço\" do próprio OneDrive.", EvInferred, "OneDrive"),
                L("up.dropbox", "{UP}\\Dropbox", Category.Nuvem, Risk.Laranja, "Dropbox", "Pasta sincronizada com o Dropbox.", "Gerencie pelo Dropbox.", EvInferred, "Dropbox"),
                L("up.icloud", "{UP}\\iCloudDrive", Category.Nuvem, Risk.Laranja, "iCloud Drive", "Pasta sincronizada com o iCloud.", "Gerencie pelo iCloud.", EvInferred, "iCloud"),
                L("up.ssh", "{UP}\\.ssh", Category.DadosPessoais, Risk.Vermelho, "Chaves SSH", "Chaves de acesso a servidores.", ActNone, EvInferred, strict: true),
                L("up.gnupg", "{UP}\\.gnupg", Category.DadosPessoais, Risk.Vermelho, "Chaves GnuPG", "Chaves criptográficas.", ActNone, EvInferred, strict: true),
                L("rad.crypto", "{RAD}\\Microsoft\\Crypto", Category.SistemaWindows, Risk.Vermelho, "Chaves criptográficas", "Chaves privadas da sua conta.", ActNone, EvWindowsLayout, strict: true),
                L("rad.protect", "{RAD}\\Microsoft\\Protect", Category.SistemaWindows, Risk.Vermelho, "Chaves de proteção de dados", "Chaves mestras de proteção de dados (DPAPI).", ActNone, EvWindowsLayout, strict: true),
                L("rad.cred", "{RAD}\\Microsoft\\Credentials", Category.SistemaWindows, Risk.Vermelho, "Credenciais", "Credenciais salvas do Windows.", ActNone, EvWindowsLayout, strict: true),
                L("lad.cred", "{LAD}\\Microsoft\\Credentials", Category.SistemaWindows, Risk.Vermelho, "Credenciais", "Credenciais salvas do Windows.", ActNone, EvWindowsLayout, strict: true),
                L("rad.certs", "{RAD}\\Microsoft\\SystemCertificates", Category.SistemaWindows, Risk.Vermelho, "Certificados", "Certificados da sua conta.", ActNone, EvWindowsLayout, strict: true),
                L("up.backup.apple", "{RAD}\\Apple Computer\\MobileSync\\Backup", Category.Backups, Risk.Laranja, "Backups de iPhone/iPad", "Cópias de segurança de aparelhos Apple feitas pelo iTunes/Dispositivos Apple.", "Gerencie pelo aplicativo da Apple. Pode ser transferido depois de verificado.", EvInferred, "Apple"),
                L("up.backup.apple2", "{UP}\\Apple\\MobileSync\\Backup", Category.Backups, Risk.Laranja, "Backups de iPhone/iPad", "Cópias de segurança de aparelhos Apple.", "Gerencie pelo aplicativo da Apple.", EvInferred, "Apple"),

                // ---------------- AppData ----------------
                L("lad", "{LAD}", Category.DadosDeProgramas, Risk.Amarelo, "AppData\\Local", "Dados locais de programas: caches, bancos de dados e configurações.", ActReview, EvKnownFolder),
                L("rad", "{RAD}", Category.DadosDeProgramas, Risk.Amarelo, "AppData\\Roaming", "Configurações e dados de programas.", ActReview, EvKnownFolder),
                L("low", "{LOW}", Category.DadosDeProgramas, Risk.Amarelo, "AppData\\LocalLow", "Dados de programas em modo restrito.", ActReview, EvInferred),
                L("lad.temp", "{TEMP}", Category.TemporariosCaches, Risk.Verde, "Temporários do usuário", "Arquivos temporários criados por programas. O Windows considera descartáveis os que não são acessados há 7 dias.", "Limpeza Segura (regra TEMP-7D): só itens antigos, fora de uso e sem assinatura de documento.", EvWinCleanup + " Valor LastAccess = 7 dias no manipulador \"Temporary Files\".", "Windows", cleanup: "TEMP-7D"),
                L("lad.d3d", "{LAD}\\D3DSCache", Category.TemporariosCaches, Risk.Verde, "Cache de sombreadores DirectX", "Sombreadores compilados pelo DirectX; recriados quando necessários.", "Limpeza Segura (regra D3DSCACHE).", EvWinCleanup + " (manipulador \"D3D Shader Cache\").", "DirectX", cleanup: "D3DSCACHE"),
                L("lad.thumbs", "{LAD}\\Microsoft\\Windows\\Explorer", Category.TemporariosCaches, Risk.Amarelo, "Caches do Explorador", "Miniaturas e ícones usados pelo Explorador de Arquivos.", "Limpeza Segura (regra THUMBCACHE) só para os arquivos thumbcache_*.db, quando não estiverem em uso.", EvWinCleanup + " (manipulador \"Thumbnail Cache\").", "Windows", cleanup: "THUMBCACHE"),
                L("lad.inetcache", "{LAD}\\Microsoft\\Windows\\INetCache", Category.TemporariosCaches, Risk.Amarelo, "Cache de Internet do Windows", "Cache de componentes de Internet do Windows.", ActWindowsTool + " (manipulador do Windows \"Internet Cache Files\").", EvWinCleanup, "Windows"),
                L("lad.wer", "{LAD}\\Microsoft\\Windows\\WER", Category.LogsRelatorios, Risk.Amarelo, "Relatórios de erros (usuário)", "Relatórios de falhas de programas.", ActWindowsTool, EvInferred, "Windows"),
                L("lad.crashdumps", "{LAD}\\CrashDumps", Category.LogsRelatorios, Risk.Amarelo, "Despejos de falhas de programas", "Despejos de memória gravados quando um programa trava.", ActReview, EvInferred),
                L("lad.packages", "{LAD}\\Packages", Category.DadosDeProgramas, Risk.Amarelo, "Dados de aplicativos da Store", "Dados de aplicativos da Microsoft Store e pacotes MSIX.", ActReview, EvWindowsLayout),
                L("lad.nvdx", "{LAD}\\NVIDIA\\DXCache", Category.TemporariosCaches, Risk.Amarelo, "Cache de sombreadores NVIDIA (DirectX)", "Sombreadores compilados pelo driver NVIDIA.", "O tamanho máximo pode ser ajustado no Painel de Controle NVIDIA (Tamanho do cache de sombreadores).", EvInferred, "NVIDIA"),
                L("lad.nvgl", "{LAD}\\NVIDIA\\GLCache", Category.TemporariosCaches, Risk.Amarelo, "Cache de sombreadores NVIDIA (OpenGL)", "Sombreadores compilados pelo driver NVIDIA.", "Ajuste pelo Painel de Controle NVIDIA.", EvInferred, "NVIDIA"),
                L("low.nvdx", "{LOW}\\NVIDIA\\PerDriverVersion\\DXCache", Category.TemporariosCaches, Risk.Amarelo, "Cache de sombreadores NVIDIA", "Sombreadores compilados pelo driver NVIDIA.", "Ajuste pelo Painel de Controle NVIDIA.", EvInferred, "NVIDIA"),
                L("lad.amd", "{LAD}\\AMD\\DxCache", Category.TemporariosCaches, Risk.Amarelo, "Cache de sombreadores AMD", "Sombreadores compilados pelo driver AMD.", "Gerencie pelo software AMD.", EvInferred, "AMD"),
                L("lad.drivefs", "{LAD}\\Google\\DriveFS", Category.Nuvem, Risk.Vermelho, "Google Drive para computador (dados e cache)", "Cache de conteúdo, metadados e arquivos ainda não enviados do Google Drive para computador.", "Nunca limpar manualmente: pode conter alterações ainda não sincronizadas. Ajuste pelo Google Drive.", EvAppLayout, "Google Drive", strict: true),

                // Navegadores (perfis protegidos; só os caches são verdes)
                L("br.chrome", "{LAD}\\Google\\Chrome\\User Data", Category.DadosDeProgramas, Risk.Vermelho, "Perfil do Google Chrome", "Senhas, histórico, favoritos, cookies e extensões.", "Para limpar dados de navegação, use o próprio Chrome (Ctrl+Shift+Del).", EvAppLayout, "Google Chrome"),
                L("br.edge", "{LAD}\\Microsoft\\Edge\\User Data", Category.DadosDeProgramas, Risk.Vermelho, "Perfil do Microsoft Edge", "Senhas, histórico, favoritos, cookies e extensões.", "Para limpar dados de navegação, use o próprio Edge (Ctrl+Shift+Del).", EvAppLayout, "Microsoft Edge"),
                L("br.brave", "{LAD}\\BraveSoftware\\Brave-Browser\\User Data", Category.DadosDeProgramas, Risk.Vermelho, "Perfil do Brave", "Senhas, histórico, favoritos, cookies e extensões.", "Use o próprio navegador para limpar dados.", EvAppLayout, "Brave"),
                L("br.vivaldi", "{LAD}\\Vivaldi\\User Data", Category.DadosDeProgramas, Risk.Vermelho, "Perfil do Vivaldi", "Dados do navegador.", "Use o próprio navegador para limpar dados.", EvAppLayout, "Vivaldi"),
                L("br.firefox", "{RAD}\\Mozilla\\Firefox\\Profiles", Category.DadosDeProgramas, Risk.Vermelho, "Perfil do Firefox", "Senhas, histórico, favoritos e extensões.", "Use o próprio Firefox para limpar dados.", EvAppLayout, "Firefox"),
                L("br.firefox.local", "{LAD}\\Mozilla\\Firefox\\Profiles", Category.TemporariosCaches, Risk.Amarelo, "Cache do Firefox", "Cache local do Firefox.", "Use o próprio Firefox (Configurações > Privacidade > Limpar dados).", EvAppLayout, "Firefox"),

                // Caches Chromium/Electron, em qualquer aplicativo dentro de AppData.
                N("cr.cache", "Cache_Data", Category.TemporariosCaches, Risk.Verde, "Cache HTTP (Chromium/Electron)", "Cópias locais de recursos da web; recriadas automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.codecache", "Code Cache", Category.TemporariosCaches, Risk.Verde, "Cache de código (Chromium/Electron)", "JavaScript e WebAssembly compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.gpucache", "GPUCache", Category.TemporariosCaches, Risk.Verde, "Cache de GPU (Chromium/Electron)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.dawn", "DawnCache", Category.TemporariosCaches, Risk.Verde, "Cache WebGPU (Chromium/Electron)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.dawngraphite", "DawnGraphiteCache", Category.TemporariosCaches, Risk.Verde, "Cache gráfico (Chromium/Electron)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.dawnwebgpu", "DawnWebGPUCache", Category.TemporariosCaches, Risk.Verde, "Cache WebGPU (Chromium/Electron)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.grshader", "GrShaderCache", Category.TemporariosCaches, Risk.Verde, "Cache de sombreadores (Chromium)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.shader", "ShaderCache", Category.TemporariosCaches, Risk.Verde, "Cache de sombreadores (Chromium)", "Sombreadores compilados; recriados automaticamente.", "Limpeza Segura (regra CHROMIUM-CACHE) quando o aplicativo estiver fechado.", EvChromium, null, "CHROMIUM-CACHE", "{LAD}", "{RAD}"),
                N("cr.sw", "Service Worker", Category.DadosDeProgramas, Risk.Amarelo, "Service Workers", "Dados de sites e aplicativos web (podem incluir conteúdo off-line).", "Use o próprio navegador para limpar dados de sites.", EvChromium, null, null, "{LAD}", "{RAD}"),

                // ---------------- Desenvolvimento ----------------
                N("dev.git", ".git", Category.Desenvolvimento, Risk.Vermelho, "Repositório Git", "Histórico do projeto e alterações que podem não estar publicadas.", ActNone, EvInferred),
                N("dev.node", "node_modules", Category.Desenvolvimento, Risk.Amarelo, "Dependências JavaScript (node_modules)", "Pacotes instalados por npm/yarn/pnpm. Podem ser reinstalados, mas isso exige internet e pode trazer versões diferentes.", "Se o projeto não estiver em uso, remova pelo próprio projeto e reinstale com o gerenciador de pacotes quando precisar.", EvInferred),
                N("dev.pycache", "__pycache__", Category.Desenvolvimento, Risk.Amarelo, "Bytecode Python", "Arquivos .pyc gerados pelo Python.", ActReview, EvInferred),
                N("dev.venv", ".venv", Category.Desenvolvimento, Risk.Amarelo, "Ambiente virtual Python", "Interpretador e pacotes Python de um projeto.", ActReview, EvInferred),
                N("dev.venv2", "venv", Category.Desenvolvimento, Risk.Amarelo, "Ambiente virtual Python", "Interpretador e pacotes Python de um projeto.", ActReview, EvInferred),
                N("dev.next", ".next", Category.Desenvolvimento, Risk.Amarelo, "Build do Next.js", "Saída de compilação e cache do Next.js.", ActReview, EvInferred),
                L("dev.nuget", "{UP}\\.nuget\\packages", Category.Desenvolvimento, Risk.Amarelo, "Pacotes NuGet", "Pacotes .NET baixados.", "Comando oficial: dotnet nuget locals all --clear (requer o SDK .NET).", EvInferred, ".NET"),
                L("dev.npmcache", "{LAD}\\npm-cache", Category.Desenvolvimento, Risk.Amarelo, "Cache do npm", "Pacotes baixados pelo npm.", "Comando oficial: npm cache clean --force.", EvInferred, "npm"),
                L("dev.pip", "{LAD}\\pip\\Cache", Category.Desenvolvimento, Risk.Amarelo, "Cache do pip", "Pacotes Python baixados.", "Comando oficial: pip cache purge.", EvInferred, "pip"),
                L("dev.uv", "{LAD}\\uv\\cache", Category.Desenvolvimento, Risk.Amarelo, "Cache do uv", "Pacotes Python baixados pelo uv.", "Comando oficial: uv cache clean.", EvInferred, "uv"),
                L("dev.yarn", "{LAD}\\Yarn\\Cache", Category.Desenvolvimento, Risk.Amarelo, "Cache do Yarn", "Pacotes baixados pelo Yarn.", "Comando oficial: yarn cache clean.", EvInferred, "Yarn"),
                L("dev.pnpm", "{LAD}\\pnpm\\store", Category.Desenvolvimento, Risk.Amarelo, "Repositório do pnpm", "Pacotes compartilhados pelos projetos pnpm.", "Comando oficial: pnpm store prune.", EvInferred, "pnpm"),
                L("dev.gradle", "{UP}\\.gradle\\caches", Category.Desenvolvimento, Risk.Amarelo, "Cache do Gradle", "Dependências e builds do Gradle.", ActReview, EvInferred, "Gradle"),
                L("dev.m2", "{UP}\\.m2\\repository", Category.Desenvolvimento, Risk.Amarelo, "Repositório Maven", "Dependências Java baixadas.", ActReview, EvInferred, "Maven"),
                L("dev.cargo", "{UP}\\.cargo\\registry", Category.Desenvolvimento, Risk.Amarelo, "Registro do Cargo", "Pacotes Rust baixados.", ActReview, EvInferred, "Rust"),
                L("dev.gomod", "{UP}\\go\\pkg\\mod", Category.Desenvolvimento, Risk.Amarelo, "Módulos Go", "Módulos Go baixados.", "Comando oficial: go clean -modcache.", EvInferred, "Go"),
                L("dev.android", "{LAD}\\Android\\Sdk", Category.Desenvolvimento, Risk.Amarelo, "Android SDK", "Ferramentas, plataformas e imagens do Android.", "Gerencie pelo SDK Manager do Android Studio.", EvInferred, "Android"),
                L("dev.avd", "{UP}\\.android\\avd", Category.Virtualizacao, Risk.Laranja, "Emuladores Android", "Discos de emuladores Android.", "Gerencie pelo Device Manager do Android Studio.", EvInferred, "Android"),
                L("dev.conda", "{UP}\\miniconda3", Category.Desenvolvimento, Risk.Amarelo, "Miniconda", "Python e ambientes conda.", "Comando oficial: conda clean --all.", EvInferred, "conda"),
                L("dev.anaconda", "{UP}\\anaconda3", Category.Desenvolvimento, Risk.Amarelo, "Anaconda", "Python e ambientes conda.", "Comando oficial: conda clean --all.", EvInferred, "conda"),
                L("dev.cache", "{UP}\\.cache", Category.TemporariosCaches, Risk.Amarelo, "Caches de ferramentas", "Caches de várias ferramentas de linha de comando.", ActReview, EvInferred),

                // ---------------- Virtualização ----------------
                L("vm.docker", "{LAD}\\Docker", Category.Virtualizacao, Risk.Laranja, "Docker Desktop", "Dados do Docker Desktop, incluindo discos virtuais com imagens, contêineres e volumes.", "Gerencie pelo Docker: docker system df mostra o uso; docker system prune remove itens não usados (revise antes).", EvAppLayout, "Docker"),
                L("vm.wsl", "{LAD}\\wsl", Category.Virtualizacao, Risk.Laranja, "WSL", "Discos de distribuições Linux do WSL.", "Os arquivos Linux ficam dentro do disco virtual; gerencie pelo WSL.", EvInferred, "WSL"),
                L("vm.vbox", "{UP}\\VirtualBox VMs", Category.Virtualizacao, Risk.Laranja, "Máquinas virtuais VirtualBox", "Discos e configurações de máquinas virtuais.", "Gerencie pelo VirtualBox.", EvInferred, "VirtualBox"),
                L("vm.vmware", "{DOCS}\\Virtual Machines", Category.Virtualizacao, Risk.Laranja, "Máquinas virtuais VMware", "Discos e configurações de máquinas virtuais.", "Gerencie pelo VMware.", EvInferred, "VMware"),
                L("vm.hyperv", "{PUBLIC}\\Documents\\Hyper-V", Category.Virtualizacao, Risk.Laranja, "Hyper-V", "Discos de máquinas virtuais Hyper-V.", "Gerencie pelo Gerenciador do Hyper-V.", EvInferred, "Hyper-V"),
                L("vm.hyperv2", "{PD}\\Microsoft\\Windows\\Virtual Hard Disks", Category.Virtualizacao, Risk.Laranja, "Hyper-V", "Discos de máquinas virtuais Hyper-V.", "Gerencie pelo Gerenciador do Hyper-V.", EvInferred, "Hyper-V"),
                X("ext.vhdx", ".vhdx", Category.Virtualizacao, Risk.Laranja, "Disco virtual (VHDX)", "Disco de máquina virtual, WSL ou Docker. Contém arquivos internos.", "Gerencie pelo programa que usa o disco."),
                X("ext.vhd", ".vhd", Category.Virtualizacao, Risk.Laranja, "Disco virtual (VHD)", "Disco de máquina virtual.", "Gerencie pelo programa que usa o disco."),
                X("ext.vmdk", ".vmdk", Category.Virtualizacao, Risk.Laranja, "Disco virtual (VMDK)", "Disco de máquina virtual VMware.", "Gerencie pelo VMware."),
                X("ext.vdi", ".vdi", Category.Virtualizacao, Risk.Laranja, "Disco virtual (VDI)", "Disco de máquina virtual VirtualBox.", "Gerencie pelo VirtualBox."),
                X("ext.qcow2", ".qcow2", Category.Virtualizacao, Risk.Laranja, "Disco virtual (QCOW2)", "Disco de máquina virtual QEMU.", "Gerencie pelo programa que usa o disco."),
                X("ext.bak", ".bak", Category.Backups, Risk.Laranja, "Cópia de segurança (.bak)", "Arquivo de backup criado por algum programa.", ActReview),
                X("ext.gguf", ".gguf", Category.InteligenciaArtificial, Risk.Laranja, "Modelo de IA (GGUF)", "Pesos de um modelo de linguagem local (llama.cpp, Ollama, LM Studio e outros).", "Remova pelo programa que gerencia o modelo, se não usar mais. Pode ser baixado de novo, mas costuma ser grande."),
                X("ext.safetensors", ".safetensors", Category.InteligenciaArtificial, Risk.Laranja, "Modelo de IA (safetensors)", "Pesos de modelos de IA (texto, imagem ou vídeo).", "Remova pelo programa que usa o modelo, se não usar mais."),
                X("ext.ckpt", ".ckpt", Category.InteligenciaArtificial, Risk.Laranja, "Checkpoint de modelo de IA", "Pesos de modelo (muito usado em geração de imagens).", "Remova pelo programa que usa o modelo, se não usar mais."),
                X("ext.iso", ".iso", Category.DadosPessoais, Risk.Laranja, "Imagem de disco (.iso)", "Imagem de disco, geralmente um instalador.", ActReview + " " + ActTransfer),

                // ---------------- IA (detalhado no módulo de IA) ----------------
                L("ai.ollama", "{UP}\\.ollama", Category.InteligenciaArtificial, Risk.Laranja, "Ollama", "Modelos e chaves do Ollama.", "Remova modelos pelo próprio Ollama: ollama rm <modelo>.", EvAppLayout, "Ollama"),
                L("ai.lmstudio", "{UP}\\.lmstudio", Category.InteligenciaArtificial, Risk.Laranja, "LM Studio", "Modelos, conversas e configurações do LM Studio.", "Gerencie os modelos pelo LM Studio (Meus modelos).", EvAppLayout, "LM Studio"),
                L("ai.hf", "{UP}\\.cache\\huggingface", Category.InteligenciaArtificial, Risk.Amarelo, "Cache do Hugging Face", "Modelos e conjuntos de dados baixados por bibliotecas do Hugging Face.", "Comandos oficiais: hf cache ls (lista) e hf cache rm / hf cache prune (remove).", EvAppLayout, "Hugging Face"),
                L("ai.claudecode", "{UP}\\.claude", Category.InteligenciaArtificial, Risk.Vermelho, "Claude Code", "Configurações, históricos de conversas, planos e extensões do Claude Code.", ActNone, EvAppLayout, "Claude Code"),
                L("ai.claudedesk", "{RAD}\\Claude", Category.InteligenciaArtificial, Risk.Vermelho, "Claude para desktop", "Sessões, configurações e dados do aplicativo Claude.", "Só os caches Chromium internos são elegíveis, com o aplicativo fechado.", EvAppLayout, "Claude"),
                L("ai.codex", "{UP}\\.codex", Category.InteligenciaArtificial, Risk.Vermelho, "OpenAI Codex", "Sessões, históricos e configurações do Codex.", ActNone, EvAppLayout, "OpenAI Codex", strict: true),
                L("ai.gemini", "{UP}\\.gemini", Category.InteligenciaArtificial, Risk.Vermelho, "Gemini CLI / Antigravity", "Configurações e históricos do Gemini CLI e do Google Antigravity.", ActNone, EvAppLayout, "Google Gemini", strict: true),
                L("ai.cursor", "{RAD}\\Cursor", Category.InteligenciaArtificial, Risk.Vermelho, "Cursor", "Configurações, espaços de trabalho e históricos do Cursor.", ActNone, EvAppLayout, "Cursor"),
                L("ai.cursorext", "{UP}\\.cursor", Category.InteligenciaArtificial, Risk.Amarelo, "Extensões do Cursor", "Extensões instaladas no Cursor.", "Gerencie pelo próprio Cursor.", EvAppLayout, "Cursor"),
                L("ai.vscode", "{RAD}\\Code", Category.Desenvolvimento, Risk.Vermelho, "Visual Studio Code", "Configurações, espaços de trabalho e históricos do VS Code.", ActNone, EvAppLayout, "VS Code"),
                L("ai.vscodeext", "{UP}\\.vscode\\extensions", Category.Desenvolvimento, Risk.Amarelo, "Extensões do VS Code", "Extensões instaladas.", "Gerencie pelo próprio VS Code.", EvAppLayout, "VS Code"),
                L("ai.antigravity", "{RAD}\\Antigravity", Category.InteligenciaArtificial, Risk.Vermelho, "Google Antigravity", "Configurações e espaços de trabalho do Antigravity.", ActNone, EvAppLayout, "Google Antigravity"),
            };
            return l;
        }

        /// <summary>Pasta reconhecida como projeto pela presença de .git, package.json, *.sln e similares.</summary>
        public static readonly KnownLocation ProjectRule = new KnownLocation
        {
            Id = "dev.project", Category = Category.Desenvolvimento, Risk = Risk.Laranja, Label = "Projeto de software",
            Purpose = "Código-fonte e arquivos de um projeto. São dados seus: nunca entram em limpeza.",
            Action = "Dependências internas (node_modules, .venv, .next) aparecem à parte como \"requer análise\".",
            Evidence = "Identificado pela presença de .git, package.json, *.sln, pyproject.toml ou arquivo de projeto equivalente.",
        };

        /// <summary>Regras dinâmicas: bibliotecas Steam adicionais lidas de libraryfolders.vdf (somente leitura).</summary>
        public static List<KnownLocation> SteamLibraries()
        {
            var list = new List<KnownLocation>();
            try
            {
                string steam = null;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    steam = k?.GetValue("SteamPath") as string;
                if (steam == null) return list;
                var vdf = Path.Combine(steam.Replace('/', '\\'), "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) return list;
                foreach (var line in File.ReadAllLines(vdf))
                {
                    var t = line.Trim();
                    if (!t.StartsWith("\"path\"", StringComparison.OrdinalIgnoreCase)) continue;
                    var parts = t.Split('"');
                    if (parts.Length < 4) continue;
                    var lib = parts[3].Replace("\\\\", "\\");
                    list.Add(L("game.steamlib:" + lib, Path.Combine(lib, "steamapps"), Category.Jogos, Risk.Laranja, "Biblioteca Steam", "Jogos instalados pelo Steam nesta biblioteca.", "Desinstale ou mova jogos pelo próprio Steam.", "Lido de libraryfolders.vdf do Steam.", "Steam"));
                }
            }
            catch (Exception ex) { AppLog.Error("steam", ex); }
            return list;
        }

        /// <summary>Regras da lista permanente de proteção definida pelo usuário.</summary>
        public static List<KnownLocation> UserProtected(IEnumerable<string> paths)
        {
            return paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p =>
                L("user:" + p, PathUtil.Normalize(p), Category.DadosPessoais, Risk.Vermelho, "Protegido por você", "Item da sua lista permanente de proteção.", "Protegido: nunca entra em limpeza ou migração automática.", EvUser)).ToList();
        }
    }
}
