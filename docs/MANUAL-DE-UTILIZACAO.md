# Manual de utilização do Sinais do PC

Versão 1.0.0 · novembro de 2026

O Sinais do PC fica na bandeja do Windows, perto do relógio, e mostra o uso do processador no próprio ícone. Ele investiga o que ocupa o armazenamento, explica de onde veio o crescimento do disco e só limpa o que é comprovadamente descartável, sempre com simulação e autorização.

Princípio do aplicativo: **investigar antes de agir, comprovar antes de recomendar, proteger antes de excluir.**

## 1. Instalação

1. Execute `SinaisDoPC-Instalador-1.0.0.exe`.
2. Se o Windows SmartScreen avisar que o aplicativo não é reconhecido, clique em "Mais informações" e em "Executar assim mesmo". O executável não tem assinatura digital. Com o **Controle Inteligente de Aplicativos (Smart App Control)** ligado, o Windows pode bloquear o aplicativo por completo. Nesse caso, ele só roda depois de assinado com um certificado de assinatura de código confiável; veja a seção de limitações da documentação técnica.
3. Escolha se quer iniciar com o Windows e se quer um atalho na Área de Trabalho. Clique em **Instalar**.

A instalação é só para a sua conta, em `%LOCALAPPDATA%\Programs\SinaisDoPC`, e não pede privilégios de administrador. O requisito é o .NET Framework 4.8, que já vem no Windows 10 (versão 1903 ou mais recente) e no Windows 11.

Para desinstalar, use Configurações > Aplicativos > Sinais do PC. A desinstalação remove o programa e os atalhos. Configurações, histórico, auditoria e quarentenas continuam em `%LOCALAPPDATA%\SinaisDoPC`, para você apagar à mão se quiser. Arquivos pessoais nunca são tocados.

## 2. Bandeja e painel compacto

- **Ícone:** mostra o uso do processador em número, atualizado a cada 2 segundos. A cor indica a faixa:
  - verde até 50%;
  - amarelo acima de 50% até 80%;
  - vermelho acima de 80%.
- **Dica ao passar o mouse:** processador, memória e espaço livre e atividade de cada disco.
- **Clique no ícone:** abre o painel compacto, sempre por cima, no canto inferior direito. O painel mostra:
  - processador e gráfico do último minuto;
  - memória usada, disponível e total;
  - GPU (uso, temperatura e memória de vídeo, quando disponíveis);
  - discos (capacidade, uso e leitura e gravação);
  - os cinco programas que mais consomem memória, processador ou E/S de disco;
  - tempo ligado desde a última inicialização.
- **Alt+Shift+M:** mostra ou esconde o painel, em qualquer programa.
- **Para esconder o painel:** clique fora dele ou pressione Esc. O aplicativo continua na bandeja.
- **Botão direito no ícone:** abre a janela completa, inicia uma análise de armazenamento, liga ou desliga a inicialização com o Windows, ou sai.

## 3. Janela principal

### Visão geral

Mostra processador, memória e armazenamento ao vivo, o que mais pesa no disco (depois da primeira análise), os alertas recentes e o estado da trava de segurança, do Google Drive e do assistente.

### Monitor de desempenho

Gráficos do último minuto de processador e memória, GPU, discos e uma tabela dos programas agrupados por executável. A tabela pode ser ordenada por memória, processador, E/S ou gravação.

### Análise de armazenamento

Clique em **Analisar**. Uma unidade inteira leva de 1 a 5 minutos. A análise é somente leitura e não baixa arquivos que estão só na nuvem. O **modo rápido** usa mais disco e processador; o padrão é o modo econômico, em prioridade baixa.

Abas:

- **Mapa:** mapa visual (treemap). Clique para ver os detalhes; clique numa pasta para entrar nela. A cor pode representar a categoria ou o risco.
- **Categorias:** composição do disco (Windows, programas, jogos, IA, máquinas virtuais, dados pessoais e outras) e totais por nível de risco.
- **Programas:** quanto cada aplicativo identificado ocupa.
- **Pastas responsáveis:** as pastas que concentram espaço de verdade.
- **Extensões, Maiores arquivos e Recentes.**
- **Conciliação:** compara o que foi identificado com o que o Windows informa como ocupado. As possíveis causas da diferença aparecem como hipóteses, nunca como fato.
- **IA e desenvolvimento:** investiga ChatGPT, Codex, Claude, Claude Code, Gemini, Antigravity, Cursor, VS Code, Ollama, LM Studio, Hugging Face, ComfyUI, Docker e WSL.
- **Duplicados:** encontra duplicados confirmados por SHA-256. Nunca apaga nada.

Cada item tem um painel de detalhes com:

- caminho, tamanho lógico e espaço em disco, arquivos e datas;
- aplicativo responsável, finalidade e risco;
- o que fazer e a evidência da regra;
- o espaço recuperável.

Os botões **Abrir no Explorador**, **Proteger** (lista permanente) e **Perguntar ao assistente** ficam no mesmo painel.

### Histórico de consumo

- Espaço livre ao longo de 24 horas, 7, 30 e 90 dias.
- Crescimento por pasta, a partir das alterações observadas.
- Arquivos recém-criados ou ampliados.
- Atividade de gravação por programa. Gravar não significa ocupar espaço.
- **Para onde foi meu espaço?**: compara duas análises completas e mostra as pastas, as categorias e os arquivos que explicam a diferença.

### Limpeza segura

1. **Execute o autoteste de segurança** uma vez por versão. Ele cria arquivos fictícios numa pasta isolada e testa o motor real contra eles. Enquanto o autoteste não for aprovado, nada destrutivo pode ser executado.
2. **Analisar e simular:** lista o que cada regra verde permitiria limpar, com caminhos, motivos, riscos, espaço estimado e o motivo de cada item ignorado.
3. **Escolha o método:**
   - **Excluir permanentemente:** libera espaço; não há recuperação pelo aplicativo.
   - **Quarentena em outro volume:** reversível; só aparece se houver outro disco com espaço.
   - **Lixeira:** reversível, mas o espaço só é liberado ao esvaziá-la.
4. **Autorize.** Na exclusão permanente, é preciso marcar a frase de ciência.
5. **Confira o resultado real:** itens concluídos, ignorados, com falha e o espaço liberado.

O histórico de operações mostra a auditoria de cada operação e permite restaurar da quarentena.

Áreas do Windows que exigem serviços ou privilégios ficam com as ferramentas oficiais do Windows (Sensor de Armazenamento e Limpeza de Disco). Para caches de ferramentas de desenvolvimento e IA, o aplicativo mostra os comandos oficiais para você copiar; ele mesmo não os executa.

### Meu Espaço na Nuvem

- Detecta o Google Drive para computador: versão, se está em execução, unidade, Meu Drive e cache.
- Cria uma estrutura de categorias no Meu Drive (Documentos, Fotografias, Vídeos, Projetos e outras).
- Explica os modos "somente na nuvem", "nuvem + cópia local" e "somente local", e onde mudá-los no próprio Google Drive.
- **Assistente de migração**, em etapas:
  1. inventário;
  2. cópia em lotes, conferida por SHA-256;
  3. e 4. conferência do envio e da integridade na nuvem pela API (opcional);
  5. relatório;
  6. conferência de uma cópia de segurança independente;
  7. só então, com nova autorização, o original vai para a Lixeira.

### Configurações e segurança

Inicialização com o Windows, limites de notificação, histórico (retenção e tamanho), lista permanente de proteção (pastas, arquivos, extensões e unidades), assistente de IA (chave, modelo e privacidade), API do Google Drive e dados do aplicativo.

## 4. Assistente de IA

Abra pelo botão **Assistente**. As perguntas rápidas cobrem os casos mais comuns, como "O que está pesando?", "Para onde foi meu espaço?" e "O que posso limpar com menor risco?".

- **Chave:** é preciso uma chave da API do Claude (Configurações e segurança). Ela é guardada com a proteção de dados do Windows (DPAPI).
- **O que é enviado:** só um resumo em texto, que você pode ver antes em **Ver dados enviados**. Por padrão, caminhos pessoais vão anonimizados.
- **Limite:** o assistente explica, mas não executa comandos, não apaga, não fecha programas e não muda configurações.

## 5. Notificações

O aplicativo avisa sobre:

- memória acima de 90% por mais de 30 segundos;
- pouco espaço em disco;
- crescimento anormal;
- programa usando muito processador ou memória;
- Google Drive parado;
- migrações concluídas ou com divergência;
- problemas em limpezas.

O mesmo tipo de alerta tem intervalo mínimo de 10 minutos, configurável. Nenhuma notificação dispara limpeza.

## 6. Modo de emergência

Abaixo de 5 GB livres (configurável), o aplicativo:

- reduz os registros ao mínimo;
- não grava instantâneos;
- não inicia transferências que possam esgotar o espaço restante.
