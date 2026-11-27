# Política de limpeza e proteção de arquivos

Versão 1.0.0 · novembro de 2026

A integridade dos seus dados vale mais que qualquer quantidade de espaço recuperado. Em qualquer dúvida, o arquivo original é preservado.

## 1. Bloqueio por padrão

Um arquivo só é elegível para limpeza se cumprir as três condições:

1. casar com uma **regra específica, documentada e tecnicamente validada**;
2. passar em **todas** as verificações de segurança, na análise e de novo no instante da operação;
3. o **autoteste de segurança** estar aprovado para a compilação exata em uso.

Arquivos antigos, grandes, ocultos, duplicados ou pouco usados **não** são descartáveis só por isso.

## 2. Níveis de risco

| Nível | Significado | Pode ser limpo? |
|---|---|---|
| Verde: baixo risco | Comprovadamente descartável e regenerável | Sim, pela Limpeza segura, com simulação e autorização |
| Amarelo: requer análise | A remoção pode afetar configurações, desempenho ou funções | Não pelo aplicativo; ele indica a ferramenta oficial |
| Laranja: dados do usuário | Pode ser organizado, transferido ou arquivado | Nunca na limpeza; só migração com conferência |
| Vermelho: protegido | Essencial ao Windows, a aplicativos ou à integridade | Nunca |
| Cinza: desconhecido | Finalidade não identificada com segurança | Nunca (exclusão bloqueada) |

## 3. Regras verdes desta versão

| Regra | Onde | Condições | Evidência |
|---|---|---|---|
| TEMP-7D | `%TEMP%` do usuário | Sem criação, modificação ou acesso há mais de 7 dias. Ignora arquivos em uso, ocultos, de sistema, somente leitura, nomes iniciados por `~`, extensões protegidas e conteúdo com assinatura de formato importante. | O Windows registra o manipulador `Temporary Files` para esta pasta com `LastAccess = 7` (chave `HKLM\...\Explorer\VolumeCaches`, lida neste PC em 26/11/2026). |
| D3DSCACHE | `%LOCALAPPDATA%\D3DSCache` | Só `.dxcache` (com assinatura SQLite, o formato do cache), `.idx` e `.val`, fora de uso. | Manipulador `D3D Shader Cache` registrado no Windows (verificado neste PC). |
| THUMBCACHE | `%LOCALAPPDATA%\Microsoft\Windows\Explorer` | Só `thumbcache_*.db` com a assinatura `CMMM` (ou `IMMM` no índice), fora de uso. Em geral o Explorador mantém esses arquivos abertos, e eles são ignorados. | Manipulador `Thumbnail Cache` registrado no Windows (verificado neste PC). |
| CHROMIUM-CACHE | Pastas `Cache_Data`, `Code Cache`, `GPUCache`, `DawnCache`, `GrShaderCache`, `ShaderCache` dentro de perfis Chromium/Electron em AppData | O perfil precisa ter o arquivo `Local State`; só nomes no formato de cache do Chromium; o perfil inteiro é bloqueado se o aplicativo estiver aberto (lockfile em uso ou processo conhecido); fora do Google DriveFS e de áreas protegidas. | Estrutura de cache do Chromium, verificada nos perfis deste PC. Senhas, histórico, cookies e dados de sites ficam em outras pastas e nunca são tocados. |

Para Windows Update, instalações anteriores, despejos de memória, logs do sistema, Otimização de Entrega e pacotes de driver, o aplicativo **não apaga nada**: ele indica as ferramentas da Microsoft (Sensor de Armazenamento e Limpeza de Disco).

Para caches de ferramentas como npm, pip, uv, NuGet, Hugging Face, Ollama e Docker, o aplicativo mostra o **comando oficial** de cada uma para você executar, se quiser. Ele mesmo não os executa.

## 4. Proteções obrigatórias

Essas proteções valem em qualquer local e são aplicadas na camada que executa as operações de arquivo (`SafeFileOps`), não só na interface.

- **Extensões:** documentos e planilhas, imagens, vídeos e áudios, código-fonte e projetos, configurações, bancos de dados, chaves e certificados, compactados e backups, discos virtuais, saves de jogos, modelos de IA e históricos de conversa (`.jsonl`). A lista completa está em `ProtectionPolicy.ProtectedExtensions`.
- **Conteúdo:** arquivos com assinatura de PDF, ZIP/Office, Office antigo, JPEG, PNG, GIF, RIFF, MP4/MOV/HEIC, Matroska, MP3, FLAC, Ogg, SQLite, 7-Zip, RAR, Photoshop, TIFF, KeePass, PEM, RTF, GZip, VHDX ou GGUF são protegidos mesmo com extensão enganosa (por exemplo, `.tmp`).
- **Nomes de pasta:** em qualquer parte do caminho, entre eles `.git`, `.svn`, `.hg`, `.ssh`, `.gnupg`, `.aws`, `.azure`, `.kube`, `.docker`, `.claude`, `.codex`, `.gemini`, `.cursor`, `Saved Games`, `My Games`, `OneDrive`, `Dropbox`, `iCloudDrive`, `DriveFS`, `Google Drive`, `Meu Drive`, `Credentials`, `Crypto`, `Protect`, `SystemCertificates`, `Vault` e `Wallet`.
- **Locais:**
  - Windows, Program Files, ProgramData e AppData\Roaming\Microsoft;
  - Documentos, Imagens, Vídeos, Músicas, Área de Trabalho, Downloads e Jogos Salvos;
  - OneDrive, o cache do Google Drive e a pasta de dados do próprio aplicativo.
- **Raízes proibidas:** a raiz de qualquer disco, o perfil do usuário, AppData e as suas subpastas Local e Roaming, Windows, Program Files e ProgramData nunca podem ser limpos inteiros.
- **Itens nunca afetados:** arquivos de nuvem (placeholders), links, junctions e hard links (apagar um nome não libera espaço) e arquivos temporários do Office (`~$`, `~WRL`).
- **Lista permanente do usuário:** pastas, arquivos, extensões e unidades adicionados por você em Configurações e segurança.

## 5. Fluxo obrigatório

1. **Analisar** sem modificar: identificação dos atributos e leitura de no máximo 64 bytes para conferir a assinatura.
2. **Identificar** só os itens elegíveis pelas regras.
3. **Simular** por completo.
4. **Informar** caminhos, motivos, riscos, espaço estimado e o motivo de cada item ignorado.
5. **Pedir autorização explícita.** Na exclusão permanente, você precisa marcar a frase de ciência sobre a impossibilidade de recuperação.
6. **Revalidar** cada item imediatamente antes da operação. O arquivo é aberto com **acesso exclusivo**, e se outro programa o usa, ele é ignorado, nunca forçado. No próprio identificador aberto são conferidos:
   - **identidade:** o mesmo volume e o mesmo índice do arquivo;
   - **conteúdo:** o mesmo tamanho e a mesma data de modificação;
   - **atributos:** nada de reparse, oculto, sistema ou somente leitura;
   - **nomes:** um único nome, sem hard links;
   - **caminho:** o caminho final real precisa ser igual ao analisado, o que impede junctions e links no caminho;
   - **regras:** política de proteção, padrão de nome, idade mínima e assinatura de conteúdo.
7. **Executar** só o autorizado. A exclusão marca o arquivo para remoção no próprio identificador validado (`FileDispositionInfo`), e o aplicativo confere depois que ele deixou de existir. O resultado real é informado: concluídos, ignorados com motivo, falhas e espaço liberado. Para referência, mostra também o espaço livre do volume antes e depois.

Se qualquer validação falhar, a operação daquele arquivo é interrompida sem excluir nada.

## 6. Métodos

| Método | Libera espaço? | Reversível? |
|---|---|---|
| Exclusão permanente | Sim | Não pelo aplicativo |
| Quarentena em outro volume | Sim, no volume de origem | Sim: cópia conferida por SHA-256 e manifesto gravado antes de remover o original |
| Lixeira | Só ao esvaziar a Lixeira (o espaço informado é zero) | Sim, pela Lixeira do Windows |

A quarentena no mesmo volume é recusada, porque não liberaria espaço.

Na **Lixeira**, o Windows só aceita a operação pelo caminho do arquivo. Para garantir que vá para a Lixeira exatamente o arquivo validado, durante toda a operação:
- todas as pastas do caminho ficam abertas sem permitir exclusão, então não podem ser renomeadas nem trocadas por uma junction;
- o próprio arquivo fica aberto, sem permitir gravações.

Depois, o aplicativo confere, nesse mesmo identificador, que o arquivo está em $Recycle.Bin. Se o Windows tentar excluí-lo sem usar a Lixeira, a exclusão é desfeita e o arquivo é preservado. Avisos e erros do Windows nessa operação não são escondidos.

## 7. Auditoria

Cada operação grava, em `%LOCALAPPDATA%\SinaisDoPC\auditoria\AAAA-MM.jsonl`, com gravação direta no disco a cada linha:

- **início:** data, método, quantidade, bytes e regras;
- **uma linha por arquivo**, logo após a operação: caminho original, regra, tamanho, resultado, motivo, espaço liberado, cópia na quarentena e SHA-256, e se é restaurável;
- **fim:** totais e espaço livre depois.

Uma operação sem "fim", por queda de energia, encerramento inesperado ou reinício, é reconhecida na abertura seguinte e conciliada, sem tocar em arquivos. O aplicativo nunca apaga a auditoria.

## 8. Inteligência artificial

O assistente de IA **não pode autorizar nem executar exclusões**. A requisição à API não declara ferramentas, a resposta é só texto e nenhuma parte dela é interpretada como comando.

## 9. Duplicados

- **Critério:** a igualdade só é confirmada por tamanho mais SHA-256 do conteúdo inteiro, nunca por nome.
- **Hard links:** do mesmo arquivo não contam como duplicados.
- **Cópias marcadas para preservar:** as que estão em programas, AppData, repositórios Git, projetos, ambientes de desenvolvimento, jogos ou pastas de backup.
- **Sem exclusão automática:** duplicados nunca são apagados pelo aplicativo nem entram na Limpeza segura. Você organiza as cópias pessoais pelo Explorador.

## 10. Migração para a nuvem

Ver `INTEGRACAO-GOOGLE-DRIVE.md`. Em resumo:

- **Originais:** só vão para a Lixeira depois de comprovados a cópia (SHA-256), a nuvem (soma de verificação do Google) e uma cópia de segurança independente (SHA-256), e com nova autorização.
- **Releitura:** cada original é relido e conferido por SHA-256 antes de ser movido.
- **Nunca migrados automaticamente:** programas, jogos, bancos de dados ativos, máquinas virtuais, ambientes de desenvolvimento e arquivos de AppData.
