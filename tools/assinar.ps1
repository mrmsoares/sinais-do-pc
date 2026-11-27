<#
  Assina executáveis e DLLs com Authenticode (SHA-256 e carimbo de tempo), usando o cmdlet oficial
  Set-AuthenticodeSignature. O certificado precisa estar no repositório do Windows do usuário
  (Cert:\CurrentUser\My) com a chave privada acessível: é assim que os certificados em nuvem
  (por exemplo, SimplySign da Certum) e os tokens USB aparecem para o Windows.

  Uso:
    pwsh -File tools\assinar.ps1 -Arquivos dist\app\SinaisDoPC.exe -CarimboDeTempo http://<servidor-da-sua-AC>
    pwsh -File tools\assinar.ps1 -Arquivos a.exe,b.dll -Certificado <impressão digital> -CarimboDeTempo http://...

  O servidor de carimbo de tempo é informado pela autoridade certificadora e precisa começar com http://
  (a API do Windows usada pelo cmdlet não aceita https://).
#>
param(
  [Parameter(Mandatory)][string[]]$Arquivos,
  [string]$Certificado,
  [Parameter(Mandatory)][string]$CarimboDeTempo,
  [System.Security.Cryptography.X509Certificates.X509Certificate2]$ObjetoCertificado
)
$ErrorActionPreference = 'Stop'
if (-not $CarimboDeTempo.StartsWith('http://')) { throw "O servidor de carimbo de tempo precisa começar com http:// (informado: $CarimboDeTempo)." }

$cert = $ObjetoCertificado
if (-not $cert) {
  $todos = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) })
  if ($Certificado) { $todos = @($todos | Where-Object { $_.Thumbprint -eq $Certificado.Replace(' ', '').ToUpperInvariant() }) }
  if ($todos.Count -eq 0) { throw "Nenhum certificado de assinatura de código válido, com chave privada, foi encontrado em Cert:\CurrentUser\My" + $(if ($Certificado) { " com a impressão digital $Certificado" } else { "" }) + "." }
  if ($todos.Count -gt 1) { throw "Há mais de um certificado de assinatura de código. Informe -Certificado com a impressão digital: " + (($todos | ForEach-Object { $_.Thumbprint + ' (' + $_.Subject + ', vence ' + $_.NotAfter.ToString('dd/MM/yyyy') + ')' }) -join '; ') }
  $cert = $todos[0]
}

foreach ($a in $Arquivos) {
  $caminho = (Resolve-Path $a).Path
  $r = Set-AuthenticodeSignature -FilePath $caminho -Certificate $cert -TimestampServer $CarimboDeTempo -HashAlgorithm SHA256 -IncludeChain NotRoot
  if (-not $r.SignerCertificate) { throw "Falha ao assinar ${caminho}: $($r.StatusMessage)" }
  $v = Get-AuthenticodeSignature -FilePath $caminho
  $carimbo = if ($v.TimeStamperCertificate) { "com carimbo de tempo" } else { "SEM carimbo de tempo" }
  Write-Host ("Assinado: {0} | {1} | {2} | {3}" -f (Split-Path $caminho -Leaf), $v.Status, $v.SignerCertificate.Subject, $carimbo) -ForegroundColor $(if ($v.Status -eq 'Valid') { 'Green' } else { 'Yellow' })
  if (-not $v.TimeStamperCertificate -and -not $ObjetoCertificado) { throw "O arquivo $caminho ficou sem carimbo de tempo: a assinatura deixaria de valer quando o certificado vencesse." }
}
