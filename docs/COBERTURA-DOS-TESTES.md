# Cobertura dos testes obrigatórios

Cada simulação pedida na especificação e o teste que a cobre. Os resultados detalhados de cada execução ficam em `RELATORIO-DE-TESTES.md`, gerado por `SinaisDoPC.Testes.exe`. O mesmo conjunto de segurança roda dentro do aplicativo pelo **autoteste** (Limpeza segura), e só a aprovação dele libera as operações destrutivas.

Todos os testes destrutivos usam uma pasta isolada (`%TEMP%\SinaisDoPC-Autoteste-*`) com arquivos fictícios criados pelo próprio teste. Nenhum arquivo pessoal é usado.

| Simulação exigida | Teste |
|---|---|
| Documentos pessoais dentro de pastas temporárias | Documento pessoal (.docx) em pasta temporária fica protegido |
| Arquivos importantes com extensão .tmp | PDF, JPEG e SQLite disfarçados de .tmp são reconhecidos pelo conteúdo |
| Arquivos bloqueados e em uso | Arquivo em uso por outro programa é ignorado na análise; cache de aplicativo aberto (lockfile em uso) é bloqueado por inteiro |
| Arquivos alterados durante uma operação | Arquivo alterado depois da análise não é apagado; arquivo substituído depois da análise não é apagado |
| Links simbólicos e junctions apontando para pastas protegidas | Junction e link simbólico não são seguidos; pasta trocada por junction depois da análise deixa o alvo protegido intacto; hard link de arquivo protegido não é elegível; durante a operação na Lixeira, as pastas do caminho não podem ser renomeadas nem trocadas; caminho que passa por junction é recusado |
| Arquivos duplicados pertencentes a aplicativos | Cópias em repositório Git e em backup são marcadas para preservar; hard link não conta como duplicado; igualdade só por SHA-256 |
| Interrupção de internet durante uma transferência | Migração: internet interrompida (arquivo não chegou à nuvem), original preservado |
| Falta de espaço durante uma migração | Migração: falta de espaço durante a cópia (falha registrada, parcial removido, original intacto); em espaço crítico nenhuma transferência é iniciada |
| Arquivos na nuvem com integridade divergente | Migração: integridade divergente na nuvem é detectada; esse arquivo nunca é candidato à remoção |
| Sincronização incompleta | Migração: sincronização incompleta (sem soma de verificação), integridade não comprovada; sem a API o envio não é dado como comprovado |
| Encerramento inesperado do aplicativo durante operações | Operação interrompida é identificada e conciliada; na migração, a retomada remove só o parcial do próprio aplicativo |
| Reinicialização do Windows | Mesmo mecanismo do encerramento inesperado: a auditoria e o estado da migração são gravados direto no disco a cada arquivo e conciliados na abertura seguinte |
| Nenhuma operação não autorizada afeta arquivos protegidos | Conferência por SHA-256 de todos os arquivos protegidos depois da execução; camada de arquivos recusa operar fora da área autorizada; raízes proibidas recusadas; trava fechada com registro de outra compilação; sem nova autorização nenhum original é removido |

Também foram testadas a precisão da varredura (comparação com a enumeração do .NET e desconto de hard links), a classificação, o JSON, a formatação e o monitoramento.

Limitação: a quarentena em outro volume não pôde ser exercitada neste PC, que tem um único volume local. A recusa da quarentena no mesmo volume foi testada.
