<#
  Sinais do PC: script de compilação.

  Compila o projeto com o compilador Roslyn que acompanha o PowerShell 7
  ($PSHOME\Microsoft.CodeAnalysis.CSharp.dll), gerando binários para o
  .NET Framework 4.8 (já presente no Windows 10 1903+ e no Windows 11).
  Não depende de SDK .NET, Visual Studio nem pacotes NuGet.

  Uso:
    pwsh -File build.ps1                 # compila Core, App, Testes e Instalador
    pwsh -File build.ps1 -Alvo App       # compila só até o App
    pwsh -File build.ps1 -Debug          # sem otimizações
    pwsh -File build.ps1 -Assinar -CarimboDeTempo http://<servidor-da-AC> [-Certificado <impressão digital>]
         # assina DLL, app, testes e instalador (o app é assinado antes de ser embutido no instalador)
#>
param(
  [ValidateSet('Core','App','Testes','Instalador','Tudo')]
  [string]$Alvo = 'Tudo',
  [switch]$Debug,
  [switch]$Assinar,
  [string]$Certificado,
  [string]$CarimboDeTempo
)

$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
$versao = (Get-Content (Join-Path $raiz 'VERSION') -Raw).Trim()
$saida = Join-Path $raiz 'dist\app'
$saidaTestes = Join-Path $raiz 'dist\testes'
$saidaInst = Join-Path $raiz 'dist'
New-Item -ItemType Directory -Force $saida, $saidaTestes | Out-Null

[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll'))

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refsBase = @(
  'mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll',
  'System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Security.dll',
  'System.Management.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',
  'System.Runtime.Serialization.dll','Microsoft.CSharp.dll','System.Numerics.dll','System.Xaml.dll'
) | ForEach-Object { Join-Path $fw $_ }
$refsWpf = @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','UIAutomationTypes.dll','UIAutomationProvider.dll') |
  ForEach-Object { Join-Path $fw "WPF\$_" }

function Get-Fontes([string[]]$pastas) {
  $arquivos = foreach ($p in $pastas) { Get-ChildItem (Join-Path $raiz $p) -Recurse -Filter *.cs }
  $arquivos | Sort-Object FullName
}

function Invoke-Compilacao {
  param(
    [string]$Nome, [string]$Tipo, [string[]]$Pastas, [string[]]$Referencias,
    [string]$Destino, [string]$Manifesto, [string]$Icone, [hashtable]$Recursos
  )
  $inicio = Get-Date
  $parse = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::new([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::Latest)
  if ($Debug) { $parse = $parse.WithPreprocessorSymbols([string[]]@('DEBUG','TRACE')) }
  else { $parse = $parse.WithPreprocessorSymbols([string[]]@('TRACE')) }

  $arvores = [System.Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
  foreach ($f in (Get-Fontes $Pastas)) {
    $texto = [Microsoft.CodeAnalysis.Text.SourceText]::From([IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8), [Text.Encoding]::UTF8)
    $arvores.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($texto, $parse, $f.FullName))
  }
  # Atributos de assembly gerados (versão e framework de destino).
  $info = @"
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("$Nome")]
[assembly: System.Reflection.AssemblyProduct("Sinais do PC")]
[assembly: System.Reflection.AssemblyDescription("Sinais do PC: monitoramento e armazenamento do Windows")]
[assembly: System.Reflection.AssemblyCompany("Sinais do PC")]
[assembly: System.Reflection.AssemblyCopyright("Sinais do PC")]
[assembly: System.Reflection.AssemblyVersion("$versao.0")]
[assembly: System.Reflection.AssemblyFileVersion("$versao.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$versao")]
[assembly: System.Runtime.InteropServices.ComVisible(false)]
"@
  $arvores.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([Microsoft.CodeAnalysis.Text.SourceText]::From($info, [Text.Encoding]::UTF8), $parse, "$Nome.AssemblyInfo.g.cs"))

  $refs = [System.Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
  foreach ($r in $Referencias) { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($r)) }

  $kind = switch ($Tipo) {
    'dll' { [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary }
    'exe' { [Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication }
    'winexe' { [Microsoft.CodeAnalysis.OutputKind]::WindowsApplication }
  }
  $opcoes = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new($kind)
  $opcoes = $opcoes.WithOptimizationLevel($(if ($Debug) { [Microsoft.CodeAnalysis.OptimizationLevel]::Debug } else { [Microsoft.CodeAnalysis.OptimizationLevel]::Release }))
  $opcoes = $opcoes.WithPlatform([Microsoft.CodeAnalysis.Platform]::AnyCpu).WithAllowUnsafe($true)
  $opcoes = $opcoes.WithNullableContextOptions([Microsoft.CodeAnalysis.NullableContextOptions]::Disable)
  $opcoes = $opcoes.WithConcurrentBuild($true).WithDeterministic($true)
  # Avisos irrelevantes para este projeto (referências a assemblies de implementação do Framework).
  $sup = [System.Collections.Generic.Dictionary[string, Microsoft.CodeAnalysis.ReportDiagnostic]]::new()
  foreach ($id in 'CS1701','CS1702','CS8019') { $sup[$id] = [Microsoft.CodeAnalysis.ReportDiagnostic]::Suppress }
  $opcoes = $opcoes.WithSpecificDiagnosticOptions($sup)

  $comp = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($Nome, $arvores, $refs, $opcoes)

  $ext = if ($Tipo -eq 'dll') { '.dll' } else { '.exe' }
  $caminhoPe = Join-Path $Destino "$Nome$ext"
  $caminhoPdb = Join-Path $Destino "$Nome.pdb"
  $pe = [IO.MemoryStream]::new(); $pdb = [IO.MemoryStream]::new()

  $manStream = $null; $icoStream = $null
  if ($Manifesto) { $manStream = [IO.File]::OpenRead($Manifesto) }
  if ($Icone) { $icoStream = [IO.File]::OpenRead($Icone) }
  $win32 = $comp.CreateDefaultWin32Resources($true, ($null -eq $manStream), $manStream, $icoStream)

  $res = [System.Collections.Generic.List[Microsoft.CodeAnalysis.ResourceDescription]]::new()
  if ($Recursos) {
    foreach ($k in $Recursos.Keys) {
      $arq = $Recursos[$k]
      $func = { [IO.File]::OpenRead($arq) }.GetNewClosure()
      $res.Add([Microsoft.CodeAnalysis.ResourceDescription]::new($k, [Func[IO.Stream]]$func, $true))
    }
  }
  $emitOpts = [Microsoft.CodeAnalysis.Emit.EmitOptions]::new().WithDebugInformationFormat([Microsoft.CodeAnalysis.Emit.DebugInformationFormat]::PortablePdb)
  $r = $comp.Emit($pe, $pdb, $null, $win32, $res, $emitOpts)
  if ($manStream) { $manStream.Dispose() }; if ($icoStream) { $icoStream.Dispose() }

  $erros = @($r.Diagnostics | Where-Object { $_.Severity -eq [Microsoft.CodeAnalysis.DiagnosticSeverity]::Error })
  $avisos = @($r.Diagnostics | Where-Object { $_.Severity -eq [Microsoft.CodeAnalysis.DiagnosticSeverity]::Warning -and $_.Id -notin @('CS1591','CS0649','CS0169','CS0414') })
  foreach ($a in ($avisos | Select-Object -First 25)) { Write-Host ("  aviso " + $a.ToString()) -ForegroundColor DarkYellow }
  if (-not $r.Success) {
    foreach ($e in ($erros | Select-Object -First 60)) { Write-Host ("  ERRO " + $e.ToString()) -ForegroundColor Red }
    throw "Falha ao compilar $Nome ($($erros.Count) erros)."
  }
  [IO.File]::WriteAllBytes($caminhoPe, $pe.ToArray())
  [IO.File]::WriteAllBytes($caminhoPdb, $pdb.ToArray())
  $seg = ((Get-Date) - $inicio).TotalSeconds
  Write-Host ("OK {0} -> {1} ({2:N0} KB, {3} avisos, {4:N1}s)" -f $Nome, $caminhoPe, ((Get-Item $caminhoPe).Length/1KB), $avisos.Count, $seg) -ForegroundColor Green
  return $caminhoPe
}

if ($Assinar -and -not $CarimboDeTempo) { throw "Com -Assinar, informe -CarimboDeTempo (URL http:// do servidor de carimbo de tempo da sua autoridade certificadora)." }
function Assinar-Arquivo([string]$arquivo) {
  if (-not $Assinar) { return }
  $parametros = @{ Arquivos = @($arquivo); CarimboDeTempo = $CarimboDeTempo }
  if ($Certificado) { $parametros.Certificado = $Certificado }
  & (Join-Path $raiz 'tools\assinar.ps1') @parametros
}

# 1) Ícone do aplicativo (desenhado em código, sem imagens externas).
$icone = Join-Path $raiz 'dist\obj\app.ico'
New-Item -ItemType Directory -Force (Split-Path $icone) | Out-Null
& (Join-Path $raiz 'tools\gerar-icone.ps1') -Destino $icone

$manifesto = Join-Path $raiz 'src\App\app.manifest'
$config = Join-Path $raiz 'src\App\App.config'

# 2) Core
$core = Invoke-Compilacao -Nome 'SinaisDoPC.Core' -Tipo dll -Pastas @('src\Core') -Referencias ($refsBase + $refsWpf) -Destino $saida
Assinar-Arquivo $core
if ($Alvo -eq 'Core') { return }

# 3) App
$app = Invoke-Compilacao -Nome 'SinaisDoPC' -Tipo winexe -Pastas @('src\App') -Referencias ($refsBase + $refsWpf + $core) -Destino $saida -Manifesto $manifesto -Icone $icone
Copy-Item $config (Join-Path $saida 'SinaisDoPC.exe.config') -Force
Assinar-Arquivo $app
if ($Alvo -eq 'App') { return }

# 4) Testes (executável de console que usa o mesmo Core do aplicativo)
Copy-Item (Join-Path $saida 'SinaisDoPC.Core.dll'), (Join-Path $saida 'SinaisDoPC.Core.pdb') $saidaTestes -Force
$testes = Invoke-Compilacao -Nome 'SinaisDoPC.Testes' -Tipo exe -Pastas @('tests') -Referencias ($refsBase + $refsWpf + (Join-Path $saidaTestes 'SinaisDoPC.Core.dll')) -Destino $saidaTestes -Manifesto $manifesto
Copy-Item $config (Join-Path $saidaTestes 'SinaisDoPC.Testes.exe.config') -Force
Assinar-Arquivo $testes
if ($Alvo -eq 'Testes') { return }

# 5) Instalador: empacota dist\app num zip embutido no executável.
$zip = Join-Path $raiz 'dist\obj\payload.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tmpPayload = Join-Path $raiz 'dist\obj\payload'
if (Test-Path $tmpPayload) { Remove-Item $tmpPayload -Recurse -Force }
New-Item -ItemType Directory -Force $tmpPayload | Out-Null
Get-ChildItem $saida -File | Where-Object { $_.Extension -in '.exe','.dll','.config','.pdb' } | Copy-Item -Destination $tmpPayload
Copy-Item (Join-Path $raiz 'docs') (Join-Path $tmpPayload 'docs') -Recurse -Force -ErrorAction SilentlyContinue
[IO.Compression.ZipFile]::CreateFromDirectory($tmpPayload, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$inst = Invoke-Compilacao -Nome "SinaisDoPC-Instalador-$versao" -Tipo winexe -Pastas @('src\Installer') -Referencias ($refsBase + $refsWpf) -Destino $saidaInst -Manifesto (Join-Path $raiz 'src\Installer\installer.manifest') -Icone $icone -Recursos @{ 'payload.zip' = $zip }
Assinar-Arquivo $inst
Write-Host "Instalador: $inst" -ForegroundColor Cyan
