# Ferramenta de desenvolvimento: reinicia o app numa página e captura a janela.
param([string]$pagina = "overview", [int]$espera = 7, [string]$extra = "", [string]$saida = (Join-Path $env:TEMP "sinaisdopc-capturas"))
New-Item -ItemType Directory -Force $saida | Out-Null
Get-Process SinaisDoPC -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
$args2 = @("--pagina=$pagina"); if ($extra) { $args2 += $extra }
Start-Process (Join-Path $PSScriptRoot "..\dist\app\SinaisDoPC.exe") -ArgumentList $args2
Start-Sleep -Seconds $espera
pwsh -NoProfile -File (Join-Path $PSScriptRoot "captura.ps1") -out (Join-Path $saida "$pagina.png")
