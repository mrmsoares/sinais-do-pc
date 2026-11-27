# Procedimentos de recuperação e restauração

Versão 1.0.0 · novembro de 2026

## O que pode ser recuperado

| Operação | Como recuperar |
|---|---|
| Exclusão permanente (Limpeza segura) | O Sinais do PC **não** consegue recuperar. Os itens eram caches e temporários regeneráveis; os programas os recriam. A auditoria registra cada caminho excluído. |
| Quarentena em outro volume | Limpeza segura > Histórico de operações > abrir a operação > **Restaurar desta quarentena**. |
| Lixeira | Pela Lixeira do Windows: botão direito no item > Restaurar. |
| Original de migração movido para a Lixeira | Pela Lixeira do Windows. A cópia continua no Google Drive, e o backup independente conferido continua onde estava. |

## Restauração da quarentena

1. Abra a Limpeza segura e role até **Histórico de operações**.
2. Expanda a operação desejada (método "quarentena").
3. Clique em **Restaurar desta quarentena**.
4. Para cada arquivo, o aplicativo:
   - confere a cópia contra o SHA-256 registrado;
   - copia de volta só se o caminho original estiver livre, sem sobrescrever nada;
   - confere o arquivo restaurado de novo por SHA-256.
5. **As cópias da quarentena são mantidas.** Descarte a pasta `SinaisDoPC-Quarentena\<operação>` manualmente quando tiver certeza.

Se o histórico local se perder, o manifesto da operação continua ao lado da quarentena: `SinaisDoPC-Quarentena\<operação>\manifesto.jsonl`. Cada linha traz o caminho original, o caminho da cópia e o SHA-256, e a restauração pode ser feita manualmente copiando de volta e conferindo o hash.

## Depois de queda de energia, travamento ou reinício

- **Limpeza:** cada arquivo é processado e registrado individualmente. A exclusão é feita no próprio identificador validado, então o arquivo é apagado por inteiro ou não é apagado, sem estado intermediário. Na abertura seguinte, o aplicativo encontra a operação sem "fim" e registra quantos itens chegaram a ser processados. Os demais não foram tocados. Na quarentena, ele confere se o original e a cópia existem e avisa se faltar algum.
- **Migração:** o estado é gravado depois de cada arquivo. Ao retomar uma migração salva, o arquivo parcial em andamento (`*.sinaisdopc-parcial`, criado pelo próprio aplicativo) é removido e a cópia recomeça. Originais nunca são removidos sem as conferências e a nova autorização.

## Desinstalação

A desinstalação remove só os arquivos listados no manifesto da instalação (`instalacao.manifesto`), os atalhos e a chave de desinstalação. Ficam preservados:

- `%LOCALAPPDATA%\SinaisDoPC` (configurações, segredos cifrados, histórico, instantâneos, auditoria, estado de migrações, registros);
- quarentenas em outros volumes;
- todos os seus arquivos pessoais.

## Registros do aplicativo

| Local | Conteúdo |
|---|---|
| `%LOCALAPPDATA%\SinaisDoPC\auditoria` | Operações de limpeza e restauração (nunca apagado pelo aplicativo) |
| `%LOCALAPPDATA%\SinaisDoPC\migracoes` | Estado de cada migração |
| `%LOCALAPPDATA%\SinaisDoPC\historico` e `instantaneos` | Histórico de consumo (retenção e limite configuráveis) |
| `%LOCALAPPDATA%\SinaisDoPC\logs` | Diagnóstico do aplicativo (dois arquivos de até 1 MB) |
| `%LOCALAPPDATA%\SinaisDoPC\autoteste.json` | Resultado do último autoteste de segurança |
