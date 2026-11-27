# Plano de assinatura de código do Sinais do PC

Versão 1.0 · 27/11/2026

## 1. Por que assinar

Neste PC, o Windows bloqueou `SinaisDoPC.exe` com a mensagem "Uma política de Controle de Aplicativo bloqueou este arquivo" (eventos 3033 e 3077 no log Microsoft-Windows-CodeIntegrity/Operational, em 26/11/2026).

A Microsoft informa que, com o **Controle Inteligente de Aplicativos (Smart App Control)** ligado:
- aplicativos sem assinatura e sem reputação conhecida são bloqueados;
- aplicativos assinados com certificado de uma autoridade do **Trusted Root Program** são permitidos.

**Status: Verificado.** Fontes: support.microsoft.com, artigo "What is Smart App Control"; learn.microsoft.com, "Smart App Control overview"; acesso em 26/11/2026.

Certificado autoassinado não resolve: o Windows não confia nele (confirmado no teste da seção 6).

## 2. Regras que valem para qualquer certificado

| Regra | Status | Fonte |
|---|---|---|
| A chave privada precisa ficar em hardware certificado (FIPS 140-2 nível 2 ou Common Criteria EAL 4+), em token físico ou serviço de nuvem com HSM. Chave em arquivo comum não é aceita. | Verificado (a data de início da regra não foi confirmada) | Ballot CSC-13 do CA/Browser Forum, cabforum.org |
| A validade máxima caiu para 460 dias nos certificados emitidos a partir de 01/03/2026, ou seja, renovação anual. | Verificado | Ballot CSC-31, cabforum.org (adotada em 17/11/2025) |
| Assinar com carimbo de tempo mantém a assinatura válida depois que o certificado vence. O cmdlet usado aqui só aceita servidor `http://`. | Verificado | Documentação do Set-AuthenticodeSignature, learn.microsoft.com |
| Um certificado EV ainda daria reputação imediata no SmartScreen. | Não verificado: os fornecedores se contradizem e não há página da Microsoft sobre isso. Para o Smart App Control, EV não é necessário. | SSL.com e Certum (alegações dos fornecedores) |

## 3. Opções para você (Brasil, pessoa física)

| Opção | Serve para você? | Custo (alegação do fornecedor, consultado em 27/11/2026) | Observações |
|---|---|---|---|
| **Microsoft Artifact Signing** (antigo Trusted Signing) | **Não.** Pessoas físicas só nos EUA e no Canadá; organizações só nos países listados, e o Brasil não está entre eles. | Preço não confirmado | Verificado em learn.microsoft.com/azure/artifact-signing/quickstart |
| **Certum Open Source Code Signing na nuvem** | Sim, se o Sinais do PC for publicado como **código aberto**. É emitido para pessoa física, com o nome precedido de "Open Source Developer". | €49 | Nuvem SimplySign, sem cartão nem leitor; até 5.000 assinaturas por mês. Antes de comprar, confirmar as condições exatas do código aberto e a validade (não verificadas). |
| **Certum Standard Code Signing na nuvem** | Provavelmente; aceitar pessoa física não foi confirmado | A partir de €209 | Para manter o código fechado |
| **Certificado OV de outra autoridade** (ex.: SSL.com) | Exige empresa registrada (CNPJ). Para pessoa física existe a modalidade IV, com preço não verificado. | OV a partir de US$129/ano, mais token (YubiKey US$379) ou assinatura em nuvem (preço não verificado) | Faz sentido se o app for publicado em nome de uma empresa sua |

### Certum Open Source: o que foi confirmado em 27/11/2026

| Ponto | Status | Fonte |
|---|---|---|
| A Certum participa do Microsoft Trusted Root Program: "Certum Trusted Network CA" consta como "Included", com uso para assinatura de código. É o que o Smart App Control exige. | Verificado | Relatório oficial do CCADB para a Microsoft, ligado à lista de participantes em learn.microsoft.com/security/trusted-root/participants-list |
| É emitido só para pessoa física. | Verificado | support.certum.eu/en/code-signing-required-documents/ |
| O projeto precisa estar publicamente disponível e mostrar claramente a sua relação com ele (por exemplo, o seu nome no repositório e na licença). | Verificado | mesma página |
| Se for usado em software distribuído comercialmente, o certificado é revogado. O Sinais do PC precisa continuar gratuito. | Verificado | mesma página |
| Documentos: documento com foto (frente e verso, com o rosto do titular), comprovante de endereço em seu nome e o endereço do projeto. Há validação automática, presencial, notarial ou por fotos. | Verificado | mesma página |
| Preço inicial de €49, com até 5.000 assinaturas por mês. | Alegação do fornecedor | shop.certum.eu/open-source-code-signing-on-simplysign.html |
| Assinatura pelo certificado no repositório do Windows, escolhido pela impressão digital (`signtool sign /sha1 ...`), com carimbo de tempo em `http://time.certum.pl`. É o mesmo mecanismo do `build.ps1 -Assinar`. | Verificado | Manual da Certum "Code Signing in the Cloud: signtool and jarsigner", files.certum.eu |
| A página não exige licença aprovada pela OSI. | Verificado (ausência da exigência na página) | shop.certum.eu |
| Elegibilidade de residentes no Brasil, validade do certificado e preço de renovação. | **Não verificado.** Confirmar com o suporte da Certum antes de comprar. | — |

## 4. Recomendação

1. **Se você aceitar publicar o código-fonte como código aberto:** Certum Open Source Code Signing na nuvem. É o menor custo, serve para pessoa física e não exige token físico.
2. **Se o código deve ficar fechado:** Certum Standard Code Signing na nuvem. Se o app for distribuído por uma empresa sua, um OV em nome da empresa.
3. **Microsoft Artifact Signing:** descartado, porque não aceita o Brasil.

Enquanto não houver certificado, para testar o app:
- use outro computador ou uma máquina virtual sem o Smart App Control ligado; ou
- desligue o Smart App Control. Isso é decisão sua e enfraquece a proteção do PC. Segundo a Microsoft, ele pode ser religado nas versões recentes, exceto se os dados de diagnóstico opcionais estiverem desligados ou o PC estiver em modo S, casos em que exige redefinir o Windows.

## 5. Roteiro depois de comprar o certificado

1. Conclua a validação de identidade com a autoridade certificadora.
2. Instale o cliente de assinatura da autoridade (no caso da Certum, o SimplySign Desktop) e conecte-o.
3. Confira se o certificado apareceu para o Windows:
   ```powershell
   Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Format-List Subject, Thumbprint, NotAfter, HasPrivateKey
   ```
4. Compile e assine. Use a impressão digital do passo 3 e o servidor de carimbo de tempo `http://` informado pela autoridade:
   ```powershell
   pwsh -File build.ps1 -Assinar -CarimboDeTempo http://time.certum.pl -Certificado <impressão digital>
   ```
   O servidor `http://time.certum.pl` é o indicado no manual da Certum. O script assina, nesta ordem: a DLL, o aplicativo, os testes e, por último, o instalador. O aplicativo é assinado antes de ser embutido no instalador. Se algum arquivo ficar sem carimbo de tempo, o script para com erro.
5. Confira as assinaturas:
   ```powershell
   Get-AuthenticodeSignature dist\app\SinaisDoPC.exe, dist\app\SinaisDoPC.Core.dll, dist\SinaisDoPC-Instalador-1.0.0.exe | Format-Table Status, Path
   ```
   Todos devem aparecer como `Valid`.
6. Rode `dist\SinaisDoPC-Instalador-1.0.0.exe`, abra o app e execute o **autoteste de segurança** (Limpeza segura). Ele precisa ser aprovado de novo a cada compilação nova.
7. Renove o certificado antes de vencer (no máximo 460 dias). Arquivos já assinados com carimbo de tempo continuam válidos.

## 6. O que já está pronto e testado

- `tools\assinar.ps1`: assina com SHA-256, cadeia sem a raiz e carimbo de tempo obrigatório. Recusa servidor `https://`, que o cmdlet não suporta. Se houver mais de um certificado, recusa adivinhar qual usar.
- `build.ps1 -Assinar`: chama o assinador em cada binário, na ordem certa, e recusa assinar sem carimbo de tempo.
- **Testado em 27/11/2026, com um certificado temporário criado só em memória, sem gravar nada no repositório de certificados e sem carimbo de tempo:**
  - a assinatura foi gravada na DLL e no aplicativo;
  - o Windows a recusou como "raiz não confiável", como esperado;
  - o identificador da compilação (MVID), usado pela trava do autoteste, ficou igual antes e depois da assinatura: assinar não invalida o autoteste;
  - o build sem `-Assinar` continua igual, e com `-Assinar` sem carimbo de tempo para com mensagem clara.
- **Não testado:** a assinatura com um certificado real e com servidor de carimbo de tempo, porque depende do certificado comprado.
