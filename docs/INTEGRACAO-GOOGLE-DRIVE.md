# Integração com o Google Drive (Meu Espaço na Nuvem)

Versão 1.0.0 · novembro de 2026

## 1. Princípios

- **Sem sincronização própria:** o Sinais do PC usa o aplicativo oficial **Google Drive para computador** e não cria mecanismo de sincronização paralelo.
- **API opcional:** a API oficial do Google Drive (v3) serve só para o que o aplicativo do Google não expõe: a cota da conta e as somas de verificação dos arquivos já enviados.
- **Nada de integração simulada:** o que não pode ser controlado por interface oficial é indicado ao usuário, com o caminho no próprio Google Drive.

## 2. Detecção (somente leitura)

| Informação | Como é obtida |
|---|---|
| Instalado e versão | Registro Uninstall (`DisplayName = "Google Drive"`) e pasta `Program Files\Google\Drive File Stream\<versão>` |
| Em execução | Processo `GoogleDriveFS.exe` |
| Modo streaming e unidade | Volume com rótulo `Google Drive` (neste PC, `G:`, sistema de arquivos FAT32) |
| Meu Drive | Pasta `Meu Drive` (ou `My Drive`) na raiz da unidade |
| Possível pasta espelhada | Pastas `My Drive`, `Meu Drive` ou `Google Drive` no perfil do usuário (inferido pelo nome) |
| Cache | `%LOCALAPPDATA%\Google\DriveFS`, ou o caminho da configuração de administrador `ContentCachePath`, quando existir; tamanho medido pela varredura somente leitura |

**Verificado neste PC (26/11/2026):** a unidade `G:` do Google Drive informa ao Windows o tamanho e o espaço livre do **disco local** (1.861 GB no total, ou seja, o tamanho do C:), não a cota da conta. Por isso o aplicativo não apresenta esse número como espaço na nuvem.

## 3. O que não é controlável por interface oficial

O aplicativo não oferece estes controles e indica onde fazer cada coisa:

- **Arquivos aguardando sincronização e progresso das transferências:** clique no ícone do Google Drive na bandeja.
- **Tornar um arquivo "disponível off-line" ou "somente on-line":** no Explorador, clique com o botão direito no item, depois em "Acesso off-line" e em "Disponível off-line". Fonte: Central de Ajuda do Google Drive, artigos 13401938 e 2375012, acesso em 26/11/2026.
- **Alternar entre transmitir e espelhar:** nas preferências do Google Drive para computador. Fonte: os mesmos artigos.

## 4. Estrutura organizada

O botão **Criar estrutura** cria, dentro do Meu Drive, a pasta principal (padrão: "Organizado pelo Sinais do PC") e as categorias configuráveis:

- Documentos;
- Fotografias;
- Vídeos;
- Projetos;
- Arquivos profissionais;
- Arquivos pessoais;
- Arquivos arquivados.

Só cria o que não existe. Nunca renomeia, move nem apaga. A estrutura fica acessível pelo Explorador, na unidade do Google Drive.

## 5. API do Google Drive (opcional)

- **Escopo:** `https://www.googleapis.com/auth/drive.metadata.readonly`, para ver metadados dos arquivos. O Google classifica esse escopo como **restrito**. Ele é aceito por `about.get` e `files.list`. Não há acesso ao conteúdo, que exigiria `drive.readonly`. Fonte: developers.google.com/workspace/drive/api/guides/api-specific-auth, acesso em 26/11/2026.
- **Autorização:** fluxo OAuth para aplicativos instalados, com PKCE e retorno em `http://127.0.0.1:<porta>`. O navegador abre a página oficial do Google; você entra e autoriza lá mesmo.
- **Credenciais:** você cria um ID de cliente OAuth do tipo **App para computador** no Google Cloud Console, ativa a API do Google Drive e se adiciona como usuário de teste. O aplicativo não traz credenciais embutidas.
- **Armazenamento:** a chave secreta do cliente e o token de atualização ficam cifrados com a DPAPI do Windows.
- **Cota:** `GET /drive/v3/about?fields=storageQuota` devolve `limit`, `usage`, `usageInDrive` e `usageInDriveTrash`. `limit` não vem quando o armazenamento é ilimitado, e em organizações os valores são os da organização. Fonte: a referência de `about` da API, acesso em 26/11/2026.
- **Somas de verificação:** `files.list` com `sha256Checksum`, `md5Checksum` e `size`. Essas somas só vêm para arquivos com conteúdo armazenado no Drive, não para Google Docs nem atalhos. Fonte: a referência de `files` da API, acesso em 26/11/2026.

**Não testado com uma conta real nesta entrega:** a conexão OAuth e as consultas foram implementadas conforme a documentação oficial, mas não foram exercitadas contra uma conta Google, porque não havia credenciais OAuth de teste. A lógica de conferência foi testada com respostas simuladas.

## 6. Assistente de migração

| Etapa | O que acontece | Se falhar |
|---|---|---|
| 1. Inventário | Lista os arquivos, verifica leitura, links, arquivos de nuvem e bloqueios (AppData, programas, Windows, jogos, `.git`, `node_modules`, ambientes Python, bancos de dados ativos, máquinas virtuais, executáveis) | O item fica "Bloqueado" com o motivo |
| 2. Cópia em lotes | Até 2 GB por lote, respeitando 2 GB livres de margem no disco onde fica o cache. A cópia vai para um arquivo parcial no destino, com SHA-256 e MD5 calculados durante a cópia. O parcial é relido e conferido e só então renomeado. Nada é sobrescrito: se o nome já existe, vira "Conflito". | Falta de espaço ou erro: o parcial é removido, o original fica intacto e o lote para |
| 3 e 4. Envio e integridade | Pela API: o arquivo precisa estar na nuvem com o mesmo tamanho e o mesmo SHA-256 (ou MD5) | Ausente: continua "Copiado" (aguardando envio). Sem soma: "integridade não comprovada". Soma diferente: "Divergente", com notificação |
| 5. Relatório | Estado e nota de cada arquivo | — |
| 6. Backup independente | Você aponta uma cópia de segurança (por exemplo, um disco externo) com a mesma estrutura, e cada arquivo é conferido por SHA-256 | Sem cópia ou diferente: o original não é candidato à remoção |
| 7. Remoção do original | Só com nova autorização, marcando a frase de ciência. O original é aberto com exclusividade, conferido (tamanho, data e SHA-256 do conteúdo inteiro, relido agora) e vai para a **Lixeira** (restaurável) | Qualquer diferença: o original é mantido |

O estado é gravado após cada arquivo (`%LOCALAPPDATA%\SinaisDoPC\migracoes`). Depois de queda de energia, encerramento ou reinício, a migração é retomada e o arquivo parcial deixado pela interrupção é removido. Só são removidos parciais criados pelo próprio aplicativo e registrados no estado.

Cuidados:

- **Duas operações diferentes:** remover uma cópia off-line é diferente de excluir um arquivo sincronizado. O aplicativo nunca exclui arquivos dentro da pasta do Google Drive para "liberar espaço local"; para isso, use "Acesso off-line" no Explorador.
- **Cache do Google Drive:** é protegido, porque pode conter alterações ainda não enviadas. Ele nunca entra em limpeza nem em migração.
- **Modo de emergência:** com espaço crítico, nenhuma transferência é iniciada.
- **Sem a API:** as etapas 3 a 7 ficam bloqueadas e os originais são preservados.
