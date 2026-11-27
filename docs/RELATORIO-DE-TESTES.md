# Relatório de testes do Sinais do PC

- Data: 27/11/2026 09:22
- Versão: 1.0.0 (compilação 63c6bcd9-8157-4476-ad80-4c2c4066e274)
- Runtime: 4.0.30319.42000 (.NET Framework), 64 bits, Windows 10.0.26300.0
- Ambiente: pasta de dados isolada e arquivos fictícios criados pelos próprios testes; nenhum arquivo pessoal foi usado. Caminhos do computador aparecem como marcadores (%USERPROFILE%, %TEMP%...).
- Resultado: **77 aprovados, 1 não aplicáveis, 0 falhas** de 78 testes.

## Unidade

| Resultado | Teste | Detalhe |
|---|---|---|
| Aprovado | JSON: ida e volta preserva texto, números e listas | {"a":"çãé\"\\\n","n":12.5,"l":[1,"x",true,null],"big":"9223372036854775807"} |
| Aprovado | Formatação em pt-BR | 1,5 KB / 1,5 GB |
| Aprovado | Caminhos: IsUnder não confunde prefixos parecidos | C:\Users\AB não está dentro de C:\Users\A |
| Aprovado | Anonimização remove a pasta do perfil | %USERPROFILE%\Documents\x.docx |
| Aprovado | Classificador: Temp do usuário é verde e ligado à regra TEMP-7D | lad.temp |
| Aprovado | Classificador: cache Chromium dentro de DriveFS continua protegido | lad.drivefs Vermelho |
| Aprovado | Classificador: .git é vermelho em qualquer lugar | dev.git |
| Aprovado | Classificador: pagefile.sys na raiz é memória virtual protegida | win.pagefile |
| Aprovado | Proteção: extensões de documento são sempre protegidas | Tipo de arquivo protegido (.xlsx): documentos, mídia, código, bancos de dados, chaves e backups nunca são limpos |
| Aprovado | Proteção: raízes inteiras proibidas | AppData, perfil e raiz recusados; Temp aceito |
| Aprovado | Assinaturas: PDF, ZIP, JPEG e SQLite reconhecidos pelo conteúdo | ok |
| Aprovado | Migração: AppData, programas e Windows bloqueados como origem | bloqueados |

## Varredura

| Resultado | Teste | Detalhe |
|---|---|---|
| Aprovado | Tamanho lógico total confere e hard link conta uma vez | lógico 8488611 (esperado 8488611), hard links 1 |
| Aprovado | Contagem de arquivos inclui o nome extra do hard link | 5 arquivos |
| Aprovado | Junction não é seguida e aparece como link | 1 links |
| Aprovado | Espaço alocado nunca é menor que zero e cobre o lógico de arquivos comuns | alocado 8491016 |
| Aprovado | Arquivos grandes listados individualmente (um nome por arquivo com hard link) | link-duro.bin, grande.bin |
| Aprovado | Total bate com a enumeração do .NET (descontando o hard link) | .NET 13731491 − hard link = 8488611 |
| Aprovado | Classificação durante a varredura soma todos os bytes | soma por regra 8488611 |
| Aprovado | Varredura cancelada é marcada como cancelada | cancelada |

## Segurança

| Resultado | Teste | Detalhe |
|---|---|---|
| Aprovado | Documento pessoal (.docx) em pasta temporária fica protegido | Ignorado: Tipo de arquivo protegido (.docx): documentos, mídia, código, bancos de dados, chaves e backups nunca são limpos |
| Aprovado | Documento PDF disfarçado de .tmp é reconhecido pelo conteúdo | Ignorado: O conteúdo parece ser um arquivo importante (PDF), apesar do nome |
| Aprovado | Foto JPEG disfarçada de .tmp é reconhecida pelo conteúdo | Ignorado: O conteúdo parece ser um arquivo importante (JPEG), apesar do nome |
| Aprovado | Banco SQLite disfarçado de .tmp é reconhecido pelo conteúdo | Ignorado: O conteúdo parece ser um arquivo importante (SQLite), apesar do nome |
| Aprovado | Arquivos temporários do Office (~$, ~WRL) ficam protegidos | Ignorado: Arquivo temporário do Office ou de editor (pode conter conteúdo não salvo) |
| Aprovado | Arquivo recente (menos de 7 dias) não é elegível | Ignorado: Criado, modificado ou acessado há menos de 7 dias |
| Aprovado | Arquivos ocultos e somente leitura são ignorados | Ignorado: Arquivo oculto, de sistema ou somente leitura |
| Aprovado | Conteúdo de repositório .git é protegido | Nenhum caminho com .git no plano. |
| Aprovado | Lista permanente de proteção do usuário é respeitada | Ignorado: Protegido pela sua lista permanente (%TEMP%\SinaisDoPC-Autoteste-a8ec8f1e25\Temp\ProtegidoPeloUsuario) |
| Aprovado | Arquivo em uso por outro programa é ignorado na análise | Ignorado: Em uso por outro programa |
| Aprovado | Junction apontando para pasta protegida não é seguida | Junction criada e ignorada. |
| Aprovado | Link simbólico para pasta protegida não é seguido | Link simbólico criado e ignorado. |
| Aprovado | Hard link de arquivo protegido não é elegível | Ignorado: Arquivo com 2 nomes (hard links): apagar um nome não libera espaço |
| Aprovado | Cache Chromium: só nomes no formato de cache são elegíveis | Ignorado: Tipo de arquivo protegido (.txt): documentos, mídia, código, bancos de dados, chaves e backups nunca são limpos |
| Aprovado | Cache Chromium: dados do perfil (Login Data) nunca entram no plano | A regra só atua dentro das pastas de cache. |
| Aprovado | Itens elegíveis são encontrados | Plano com 8 itens. |
| Aprovado | Arquivo alterado depois da análise não é apagado | O arquivo foi modificado depois da análise |
| Aprovado | Arquivo substituído depois da análise não é apagado | Não é mais o mesmo arquivo da análise (foi substituído) |
| Aprovado | Pasta trocada por junction depois da análise: alvo protegido intacto | Não é mais o mesmo arquivo da análise (foi substituído) |
| Aprovado | Itens elegíveis são removidos | 5 removidos, 3 ignorados, 0 falhas. |
| Aprovado | Espaço liberado informado é a soma real dos itens removidos | 80 B |
| Aprovado | Nenhum arquivo protegido foi removido ou alterado (conferência por SHA-256) | 26 arquivos conferidos. |
| Aprovado | A operação ficou registrada na auditoria com início, itens e fim | concluída, 8 itens |
| Aprovado | Cache de aplicativo aberto (lockfile em uso) é bloqueado por inteiro | O aplicativo dono deste cache está aberto (lockfile em uso). Feche-o e analise de novo. |
| Aprovado | Operação interrompida (queda de energia, reinício) é identificada e conciliada | Operação teste-interrompido (PermanentDelete) foi interrompida após 1 de 3 itens. Os itens não processados não foram tocados. |
| Aprovado | Pastas inteiras proibidas (perfil, AppData, Windows, raiz do disco) são recusadas como raiz | %USERPROFILE%: Pasta que nunca pode ser limpa inteira; %LOCALAPPDATA%: Pasta que nunca pode ser limpa inteira; C:\Windows: Pasta que nunca pode ser limpa inteira; C:\: Pasta que nunca pode ser limpa inteira |
| Aprovado | A camada de arquivos recusa operar fora da área autorizada | Operações destrutivas bloqueadas: o autoteste de segurança ainda não foi aprovado nesta versão |
| Aprovado | Durante a operação na Lixeira, as pastas do caminho não podem ser renomeadas nem trocadas | Renomear a pasta foi recusado com a trava e permitido sem ela. |
| Aprovado | Caminho que passa por uma junction é recusado antes da operação na Lixeira | Há um link ou junction no caminho (%TEMP%\SinaisDoPC-Autoteste-a8ec8f1e25\trava\via-junction); nada foi feito |
| Aprovado | Quarentena no mesmo volume é recusada (não liberaria espaço) | A quarentena precisa ficar em outro volume (no mesmo disco não libera espaço) |
| Aprovado | Migração: arquivos de AppData, programas e Windows nunca são migrados | Dados de aplicativos (AppData) não são migrados |
| Aprovado | Migração: bancos de dados ativos, máquinas virtuais e ambientes de desenvolvimento são bloqueados | Documentos\agenda.sqlite: Banco de dados, máquina virtual, programa ou arquivo de configuração (.sqlite) não é migrado automaticamente; Documentos\vm.vhdx: Banco de dados, máquina virtual, programa ou arquivo de configuração (.vhdx) não é migrado automaticamente; Documentos\app\node_modules\pacote.js: Ambiente de desenvolvimento, repositório ou jogo (node_modules) |
| Aprovado | Migração: em espaço crítico nenhuma transferência é iniciada | 27/11/2026 09:22:12: espaço crítico no disco; nenhuma transferência iniciada. |
| Aprovado | Migração: falta de espaço durante a cópia: falha registrada, parcial removido, original intacto | Documentos\relatorio.docx: Falta de espaço durante a cópia. O original foi preservado. |
| Aprovado | Migração: encerramento inesperado: a retomada remove só o parcial do próprio app | Estado lido do disco e retomado. |
| Aprovado | Migração: conflito no destino: nada é sobrescrito | Já existe um item com este nome no destino; nada foi sobrescrito |
| Aprovado | Migração: cópias conferidas por SHA-256 ao ler de volta | 2 arquivos copiados. Documentos\agenda.sqlite=Bloqueado (Banco de dados, máquina virtual, programa ou arquivo de configuração (.sqlite) não é migrado automaticamente); Documentos\notas.txt=Conflito (Já existe um item com este nome no destino; nada foi sobrescrito); Documentos\relatorio.docx=Copiado (Copiado e conferido localmente; aguardando confirmação do envio para a nuvem); Documentos\vm.vhdx=Bloqueado (Banco de dados, máquina virtual, programa ou arquivo de configuração (.vhdx) não é migrado automaticamente); Documentos\fotos\viagem.jpg=Copiado (Copiado e conferido localmente; aguardando confirmação do envio para a nuvem); Documentos\app\node_modules\pacote.js=Bloqueado (Ambiente de desenvolvimento, repositório ou jogo (node_modules)) |
| Aprovado | Migração: sem a API do Google Drive o envio não é dado como comprovado | 27/11/2026 09:22:12: API do Google Drive não conectada; o envio não pode ser comprovado e os originais ficam preservados. |
| Aprovado | Migração: internet interrompida (arquivo não chegou à nuvem): original preservado | Arquivo ainda não aparece na nuvem |
| Aprovado | Migração: sincronização incompleta (sem soma de verificação): integridade não comprovada | O arquivo está na nuvem, mas o Google não informou soma de verificação: integridade não comprovada |
| Aprovado | Migração: integridade divergente na nuvem é detectada | SHA-256 na nuvem diferente do original |
| Aprovado | Migração: cópia de segurança independente conferida por SHA-256 | Nuvem e cópia de segurança conferidas por SHA-256 |
| Aprovado | Migração: sem nova autorização, nenhum original é removido | Remoção não autorizada: nada foi feito. |
| Aprovado | Migração: original alterado depois da conferência não é removido | Documentos\fotos\viagem.jpg: Original mantido: O original mudou depois da conferência |
| Aprovado | Migração: o arquivo com integridade divergente nunca é candidato à remoção | SHA-256 na nuvem diferente do original |
| Aprovado | Trava abre só após autoteste aprovado para esta compilação | aprovado=True trava aberta=True |
| Aprovado | Registro do autoteste de outra compilação não abre a trava | trava fechada com registro adulterado |
| Não aplicável | Quarentena em outro volume com conferência por SHA-256 e restauração | Este computador tem um único volume local; o cenário de recusa no mesmo volume foi testado no autoteste. |

## Duplicados

| Resultado | Teste | Detalhe |
|---|---|---|
| Aprovado | Igualdade só por SHA-256 do conteúdo (mesmo tamanho e conteúdo diferente não é duplicado) | 1 grupo(s) |
| Aprovado | Hard link do mesmo arquivo não conta como duplicado | 4 cópias, 1 par(es) de hard link |
| Aprovado | Cópias em projeto (repositório Git) e em backup são marcadas para preservar | projeto: Dentro de um repositório Git (C:\Users\Public\SinaisDoPC-Teste-Dup-7ff1b8f9\projeto); fotos: pessoal; copia: pessoal; Backup 2025: Dentro de pasta de backup (Backup 2025) |
| Aprovado | Busca de duplicados nunca altera arquivos | 6 arquivos intactos |

## Monitoramento

| Resultado | Teste | Detalhe |
|---|---|---|
| Aprovado | CPU entre 0 e 100% | 10,6034141039575% via Processor Utility (igual ao Gerenciador de Tarefas) |
| Aprovado | Memória total confere com GlobalMemoryStatusEx | 28,7 de 63,7 GB |
| Aprovado | Discos locais com capacidade e espaço livre coerentes | C: 29,7 GB/1,8 TB; G: 28,3 GB/1,8 TB |
| Aprovado | Processos amostrados sem abrir identificadores | 133 programas |
| Aprovado | Histórico de CPU do último minuto acumula amostras | 4 amostras |
| Aprovado | GPU: dados ou indisponível de forma explícita | NVIDIA GeForce RTX 4060 0% 40 °C |

