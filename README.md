# Sinais do PC

Central de monitoramento de hardware, diagnóstico de armazenamento, limpeza segura e gerenciamento de arquivos em nuvem para Windows 10 e 11.

**Investigar antes de agir, comprovar antes de recomendar, proteger antes de excluir.**

## O que faz

- **Bandeja:** o uso do processador aparece no ícone, em número e com cor (verde até 50%, amarelo até 80%, vermelho acima). O painel compacto abre com um clique ou com Alt+Shift+M.
- **Monitor de desempenho:** processador, memória, GPU (uso, temperatura e VRAM), discos e os programas que mais consomem.
- **Análise de armazenamento:** somente leitura, sem baixar arquivos de nuvem. Inclui:
  - treemap navegável;
  - categorias e programas;
  - pastas responsáveis, extensões e maiores arquivos;
  - conciliação com o sistema de arquivos;
  - ferramentas de IA e desenvolvimento;
  - duplicados por SHA-256.
- **Histórico de consumo:** espaço livre (24 h a 90 dias), crescimento por pasta, gravação por programa e "Para onde foi meu espaço?".
- **Limpeza segura:** bloqueio por padrão, regras verdes documentadas, simulação, autorização, revalidação de cada arquivo, auditoria e quarentena restaurável. Tudo travado até o autoteste de segurança passar.
- **Meu Espaço na Nuvem:** Google Drive para computador, estrutura organizada e migração com conferência por SHA-256, nuvem e backup.
- **Assistente com a API do Claude:** explica os diagnósticos e não executa nada.

## Instalar

Execute `dist\SinaisDoPC-Instalador-1.0.0.exe`. A instalação é por usuário e não pede administrador. Requer o .NET Framework 4.8, que já vem no Windows 10 1903+ e no Windows 11.

## Compilar

```powershell
pwsh -File build.ps1
```

Usa o compilador Roslyn que acompanha o PowerShell 7; não precisa de SDK nem de pacotes NuGet. Para assinar: `pwsh -File build.ps1 -Assinar -CarimboDeTempo http://<servidor> -Certificado <impressão digital>`. Saídas:

- `dist\app`: aplicativo;
- `dist\testes`: bateria de testes;
- `dist\SinaisDoPC-Instalador-<versão>.exe`: instalador.

## Testar

```powershell
.\dist\testes\SinaisDoPC.Testes.exe docs\RELATORIO-DE-TESTES.md
```

## Documentação

- [Manual de utilização](docs/MANUAL-DE-UTILIZACAO.md)
- [Documentação técnica e limitações](docs/DOCUMENTACAO-TECNICA.md)
- [Política de limpeza e proteção](docs/POLITICA-DE-LIMPEZA-E-PROTECAO.md)
- [Integração com o Google Drive](docs/INTEGRACAO-GOOGLE-DRIVE.md)
- [Recuperação e restauração](docs/RECUPERACAO-E-RESTAURACAO.md)
- [Relatório de testes](docs/RELATORIO-DE-TESTES.md) e [cobertura dos testes obrigatórios](docs/COBERTURA-DOS-TESTES.md)
- [Fontes verificadas](docs/FONTES-VERIFICADAS.md)
- [Plano de assinatura de código](docs/PLANO-DE-ASSINATURA.md) (necessário com o Smart App Control ligado)

## Autor e licença

Criado e mantido por **Marcos Soares** ([@mrmsoares](https://github.com/mrmsoares)).

Software livre e gratuito, distribuído sob a [licença MIT](LICENSE). Use, estude, modifique e redistribua à vontade, mantendo o aviso de direitos autorais.

O Sinais do PC é oferecido "como está", sem garantias. Ele foi feito para nunca apagar dados pessoais e para travar operações destrutivas até o autoteste de segurança passar, mas mantenha sempre backups dos seus arquivos importantes.
