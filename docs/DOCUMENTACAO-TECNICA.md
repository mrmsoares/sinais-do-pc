# Documentação técnica do Sinais do PC

Versão 1.0.0 · novembro de 2026

## 1. Arquitetura

| Componente | Arquivo | Papel |
|---|---|---|
| Núcleo | `SinaisDoPC.Core.dll` | Monitoramento, varredura, classificação, histórico, limpeza segura, duplicados, IA, Google Drive, migração, assistente e alertas. Sem interface. |
| Aplicativo | `SinaisDoPC.exe` | WPF: bandeja, painel compacto, janela principal com 7 módulos, atalho global e notificações. |
| Testes | `SinaisDoPC.Testes.exe` | Bateria de testes no mesmo runtime do app; gera `RELATORIO-DE-TESTES.md`. |
| Instalador | `SinaisDoPC-Instalador-1.0.0.exe` | Instalação por usuário, com o pacote do app embutido. |

- **Plataforma:** .NET Framework 4.8, que já vem no Windows 10 1903+ e no Windows 11. Processo de 64 bits, interface WPF, DPI por monitor (PerMonitorV2) e caminhos longos habilitados no manifesto.
- **Compilação:** `pwsh -File build.ps1`. Usa o compilador Roslyn que acompanha o PowerShell 7 (`$PSHOME\Microsoft.CodeAnalysis.CSharp.dll`). Não há dependência de SDK, Visual Studio ou pacotes NuGet.
- **Sem bibliotecas externas:** JSON, gráficos, treemap e ícones (caminhos SVG em `src/App/Icons.cs`) foram escritos no projeto.

### Estrutura do código

```
src/Core/Native        P/Invoke: kernel32, pdh, ntdll, dxgi, nvml, shell32, rstrtmgr
src/Core/Monitoring    SystemMonitor (CPU, memória, discos, GPU), ProcessSampler
src/Core/Storage       VolumeScanner, ScanModel, Classifier, KnowledgeBase, StorageService (conciliação)
src/Core/Safety        ProtectionPolicy, FileSignatures, CleanupRules, CleanupEngine, SafeFileOps, AuditLog, SelfTest/SafetyGate
src/Core/History       HistoryService (espaço livre, crescimento, gravação, instantâneos, comparação)
src/Core/AiTools       AiInvestigator
src/Core/Duplicates    DuplicateFinder
src/Core/Cloud         GoogleDrive, DriveApi, Migration, MigrationSelfTest
src/Core/Assistant     ClaudeAssistant, ContextBuilder
src/Core/Alerts        AlertEngine
src/App                Program/AppHost, Tray, HotKey, PanelWindow, MainWindow, Pages/*, Charts, Theme, Icons
src/Installer          Instalador e desinstalador
tests                  Executável de testes
```

## 2. Monitoramento

| Medida | Fonte |
|---|---|
| Processador | Contador PDH `\Processor Information(_Total)\% Processor Utility`, a mesma métrica do Gerenciador de Tarefas no Windows 10/11, limitado a 100%. Alternativas: `% Processor Time` e depois `GetSystemTimes`. |
| Memória | `GlobalMemoryStatusEx` (física e confirmada). |
| Discos | `GetDiskFreeSpaceEx`; atividade pelos contadores PDH `LogicalDisk(*)` (bytes/s de leitura e gravação e tempo ativo = 100 − % ocioso). Unidades de rede ficam de fora para nunca travar a coleta. |
| GPU | Uso pelos contadores `GPU Engine(*)\Utilization Percentage`, somados por motor e usando o motor mais ocupado, como o Gerenciador de Tarefas. VRAM em uso: `GPU Adapter Memory(*)\Dedicated Usage`. Nomes e VRAM total: DXGI. Temperatura: NVML (`nvml.dll`, instalado pelo driver NVIDIA), só em placas NVIDIA. Sem fonte disponível, aparece "indisponível". |
| Processos | Uma única chamada a `NtQuerySystemInformation(SystemProcessInformation)`, sem abrir identificadores de processo. CPU e E/S por diferença entre amostras; memória = conjunto de trabalho privado. Agrupados pelo nome do executável. |
| Tempo ligado | `GetTickCount64`. |

**Custo:** a coleta básica roda a cada 2 s. GPU e processos só são coletados com uma tela visível; o rastreador de gravação faz uma amostra própria por minuto. Memória medida neste PC: cerca de 120 MB de conjunto de trabalho com a janela aberta e sem análise carregada, e cerca de 230 MB com a análise do C: inteiro (10,7 milhões de arquivos) em memória.

## 3. Investigador de armazenamento

### Leitura

- **Diretórios:** `GetFileInformationByHandleEx(FileIdExtdDirectoryInfo)` em cada diretório aberto com `FILE_FLAG_OPEN_REPARSE_POINT`. Cada entrada traz tamanho lógico (EndOfFile), espaço alocado, atributos, marca de reparse e identificador de 128 bits. **Nenhum arquivo é aberto para isso**, então nenhum arquivo de nuvem é baixado. Em sistemas de arquivos sem essa classe (FAT/exFAT), a leitura cai para `FileIdBothDirectoryInfo`.
- **Links:** junctions, links simbólicos, pontos de montagem e aliases de execução não são seguidos e aparecem na conciliação. Diretórios de provedores de nuvem (marca `IO_REPARSE_TAG_CLOUD*`) são percorridos; os arquivos de nuvem contam pelo espaço alocado localmente.
- **Hard links:** no NTFS, o identificador traz o número do registro na MFT. Um mapa de bits por registro (cerca de 1 bit por arquivo) garante que cada arquivo seja contado uma única vez. Fora do NTFS, a deduplicação usa um conjunto de identificadores.
- **Compactados, esparsos, WOF e deduplicados:** o espaço real vem de `GetCompressedFileSize`, exceto em arquivos de nuvem.
- **Arquivos de 256 MB ou mais:** o tamanho é confirmado no próprio arquivo (`FILE_STANDARD_INFO`, com `FILE_FLAG_OPEN_NO_RECALL`), porque a entrada do diretório pode estar desatualizada.

### Memória

Cada pasta é fechada assim que toda a sua subárvore termina. Subpastas menores que 1 MB são agrupadas, e arquivos a partir de 4 MB ficam listados individualmente. A classificação acontece durante a varredura, arquivo a arquivo, por isso os totais por categoria e por regra são exatos mesmo com o agrupamento.

### Desempenho medido neste PC

| Medida | Valor |
|---|---|
| Pastas | 1.356.366 |
| Arquivos | 10.668.751 |
| Tempo da varredura do C: | 51,8 s (modo econômico, 3 threads) |
| Pico de memória gerenciada do scanner | 76 MB |

### Classificação

- **Base de conhecimento:** cerca de 150 regras (`KnowledgeBase.cs`) por caminho com marcadores de pastas conhecidas, por nome de pasta em qualquer lugar (`.git`, `node_modules`, caches Chromium) e por nome ou extensão de arquivo.
- **Escolha da regra:** vale a mais específica. Áreas estritamente protegidas (por exemplo, Google DriveFS, credenciais e WinSxS) não aceitam regras por nome dentro delas.
- **Projetos:** pastas comuns com `.git`, `package.json`, `*.sln`, `pyproject.toml` e afins viram "Projeto de software" (dados do usuário).
- **Evidência:** cada regra informa a sua. "Verificado" quer dizer, por exemplo, que o manipulador de limpeza `VolumeCaches` foi lido neste PC. "Inferido" quer dizer que a finalidade foi deduzida de nome e estrutura, e isso nunca autoriza limpeza.

### Conciliação

- **Valor do Windows:** ocupado = total − livre (`GetDiskFreeSpaceEx`).
- **Identificado:** soma do espaço alocado do que foi lido.
- **Diferença:** sai como "não identificado". Os componentes que o Windows não deixa medir sem privilégios aparecem como possibilidades, nunca como explicação: System Volume Information, metadados do NTFS, armazenamento reservado, pastas sem permissão e arquivos alterados durante a varredura.
- **Tamanho da MFT:** só é consultado (`FSCTL_GET_NTFS_VOLUME_DATA`) quando o Windows permite; neste PC, sem elevação, ele recusou.

## 4. Módulo de IA

O `AiInvestigator` detecta cada ferramenta por vários sinais:

- programas instalados (registro Uninstall, só leitura);
- pacotes MSIX (`%LOCALAPPDATA%\Packages`);
- processos em execução;
- variáveis de ambiente de caminho (`HF_HOME`, `HF_HUB_CACHE`, `TORCH_HOME`, `OLLAMA_MODELS`, `CODEX_HOME`);
- configurações dos próprios programas (pasta de modelos do LM Studio, pasta de dados do Docker);
- distribuições do WSL (registro `Lxss`, só leitura);
- busca por pastas de ComfyUI e afins.

**Valores de tokens nunca são lidos.** Cada subpasta é classificada por tipo: programa, versões, modelos, cache regenerável, cache sem comprovação, históricos, projetos, configurações, logs, mídia gerada, ambientes, máquina virtual, extensões ou desconhecido. Só "cache regenerável" (caches Chromium) é verde. A pasta inteira de uma ferramenta nunca é descartável. O conteúdo de conversas e credenciais não é aberto.

## 5. Histórico

- **Espaço livre:** por volume, a cada 10 minutos (`livre-AAAA-MM.jsonl`).
- **Crescimento por pasta:** um `FileSystemWatcher` por volume fixo registra caminhos alterados. A cada 10 minutos, o tamanho real de cada um é medido e comparado com o último conhecido.
  - **Agrupamento:** até 6 níveis no perfil do usuário e 3 fora dele.
  - **Limites:** 200 mil caminhos por intervalo e 300 mil tamanhos lembrados.
  - **Eventos perdidos:** quando há estouro, o intervalo é marcado como parcial.
- **Gravação por processo:** bytes gravados por minuto, acumulados por hora (`gravacao-*.jsonl`). Aparecem à parte porque gravar não é ocupar.
- **Instantâneos:** cada varredura completa de unidade grava um instantâneo comprimido com as pastas a partir de 64 MB (até 7 níveis), as categorias e os 400 maiores arquivos. O recurso "Para onde foi meu espaço?" compara dois instantâneos e atribui cada variação ao nível mais profundo que a concentra.
- **Varredura automática:** a cada 24 h (configurável), em segundo plano, com o processador abaixo de 30% e fora do modo de emergência.
- **Retenção:** os registros do próprio aplicativo mais antigos que a retenção (padrão de 90 dias) são removidos. O total fica limitado (padrão de 50 MB), sem nunca remover o registro do dia corrente.

## 6. Limpeza segura

Ver `POLITICA-DE-LIMPEZA-E-PROTECAO.md`. Em resumo:

- **Uma única porta de saída:** só `SafeFileOps` apaga ou move arquivos, e a política de proteção é aplicada nessa camada.
- **Arquivo travado durante a operação:** cada arquivo é aberto com acesso exclusivo e revalidado no próprio identificador. A exclusão é feita por `FileDispositionInfo` nesse mesmo identificador, sem janela entre validar e apagar.
- **Trava:** `SafetyGate` mantém as operações destrutivas bloqueadas até o autoteste passar para a compilação exata, identificada pelo MVID do módulo do Core.

## 7. Assistente de IA

- **Requisição:** `POST https://api.anthropic.com/v1/messages`, com os cabeçalhos `x-api-key` e `anthropic-version: 2023-06-01`.
- **Modelo padrão:** `claude-opus-5-5`; Sonnet 5.5 e Haiku 5.5 podem ser escolhidos.
- **Situação da documentação em 26/11/2026:** a página de versões lista 2026-10-21 como a versão mais recente e recomenda usá-la. A 2023-06-01 continua aceita e não aparece como descontinuada. A documentação também trata `x-api-key` como alternativa legada, ainda aceita, ao cabeçalho `Authorization: Bearer`. A atualização do formato é um ponto de manutenção previsto.
- **Sem ferramentas:** a requisição não declara ferramentas, então a resposta é só texto e nada nela é interpretado como ação.
- **Contexto:** montado por `ServicesHub.BuildAssistantContext()` e mostrado ao usuário antes do envio. Sem autorização, caminhos pessoais são anonimizados.

## 8. Segredos e privacidade

- **Segredos:** a chave da API do Claude, o segredo e o token de atualização do Google ficam em `segredos.dat`, cifrado com `ProtectedData` (DPAPI, escopo do usuário).
- **Configurações:** `configuracoes.json`.
- **Sem telemetria:** os dados saem do computador só nas chamadas do assistente e da API do Google Drive, quando você as configura.

## 9. O que o aplicativo nunca faz

- fechar programas;
- desinstalar aplicativos;
- modificar o registro do Windows;
- desabilitar serviços;
- alterar permissões de arquivos;
- forçar exclusões;
- apagar pastas inteiras.

Exceções, explícitas e iniciadas por você:

- a inicialização com o Windows usa um atalho na pasta Inicializar;
- o instalador grava a chave de desinstalação em HKCU.

## 10. Limitações técnicas conhecidas

1. **Pastas restritas:** sem privilégios de administrador, ficam ilegíveis System Volume Information, as pastas de outros usuários e algumas pastas do sistema. O aplicativo lista essas pastas e oferece reabrir como administrador.
2. **Precisão do crescimento por pasta:** o rastreador mede a partir da primeira alteração que observa; arquivos alterados antes disso entram com o tamanho daquele momento. Sem privilégios de administrador não há acesso ao diário USN do NTFS.
3. **Atribuição a programas:** a gravação por processo vem dos contadores de E/S do Windows, que incluem rede e dispositivos. O aplicativo não atribui ocupação a um processo só por isso.
4. **Temperatura da GPU:** só em placas NVIDIA com driver que instala `nvml.dll`. Nas demais aparece "indisponível".
5. **Cota da conta e status de sincronização do Google Drive:** o Google Drive para computador não oferece interface oficial para outros programas lerem a cota, os arquivos pendentes ou o progresso das transferências. A cota exige a API do Google Drive (opcional). O status fica no próprio ícone do Google Drive na bandeja.
6. **Disponibilidade off-line:** "somente na nuvem" e "disponível off-line" só podem ser alterados pelo menu de contexto do Google Drive no Explorador. O aplicativo indica onde fazer e não simula esse controle.
7. **API do Google Drive:** o escopo `drive.metadata.readonly` é classificado pelo Google como restrito. Para uso pessoal, o usuário cria o próprio cliente OAuth ("App para computador") e se adiciona como usuário de teste. **A conferência na nuvem não foi testada contra uma conta Google real nesta entrega**, porque não havia credenciais OAuth; a lógica foi testada com respostas simuladas (integridade divergente, sincronização incompleta, envio ausente).
8. **Quarentena:** exige outro volume com espaço. Neste PC há um único volume local, então só existem exclusão permanente e Lixeira.
9. **Regra de temporários:** extensões de código, mídia e dados (`.html`, `.js`, `.png`, `.json`...) ficam protegidas em qualquer lugar, inclusive em `%TEMP%`. Isso reduz o espaço elegível em troca de segurança. Neste PC, a simulação encontrou poucos bytes elegíveis no Temp.
10. **Caches Chromium com o aplicativo aberto:** são bloqueados por inteiro; feche o navegador ou o aplicativo e simule de novo.
11. **Assinatura digital:** os executáveis não são assinados, e o SmartScreen pode pedir confirmação.
12. **Controle Inteligente de Aplicativos (Smart App Control):** neste PC, o Windows passou a bloquear o executável compilado e o instalado, com a mensagem "Uma política de Controle de Aplicativo bloqueou este arquivo" (eventos 3033 e 3077 no log Microsoft-Windows-CodeIntegrity/Operational). Versões anteriores do mesmo build tinham rodado. A Microsoft informa que, com o Smart App Control ligado, apps sem assinatura e sem reputação conhecida são bloqueados, e apps assinados com certificado de uma autoridade do Trusted Root Program são permitidos. Fontes: support.microsoft.com (artigo "What is Smart App Control") e learn.microsoft.com ("Smart App Control overview"), acesso em 26/11/2026. Para distribuir sem bloqueio, os executáveis precisam ser assinados com um certificado de assinatura de código confiável. Desligar o Smart App Control é decisão do usuário: segundo a Microsoft, pode ser religado em versões recentes, exceto se os dados de diagnóstico opcionais estiverem desligados ou o PC estiver em modo S, casos em que exige redefinir o Windows.
13. **Idioma:** a interface é só em português do Brasil.
