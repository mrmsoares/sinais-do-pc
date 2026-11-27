# Ferramenta de desenvolvimento: aciona botões pela automação de interface e captura a janela.
param([string]$lista, [string]$prefixo = "aba", [int]$espera = 2)
$nomes = $lista.Split("|")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$sp = Join-Path $env:TEMP "sinaisdopc-capturas"; New-Item -ItemType Directory -Force $sp | Out-Null
$p = Get-Process SinaisDoPC | Where-Object { $_.MainWindowTitle -eq "Sinais do PC" } | Select-Object -First 1
$win = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$i = 0
foreach ($n in $nomes) {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $n)
  $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
  if (-not $el) {
    # botões com ícone: o nome fica no texto interno
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) { if ($e.Current.Name -eq $n -and $e.Current.ControlType.ProgrammaticName -eq 'ControlType.Text') { $el = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($e); break } }
  }
  if (-not $el) { "nao achei: $n"; continue }
  $o = $null
  $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
  for ($k = 0; $k -lt 4 -and $el; $k++) {
    $t = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$t) -or $el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$t) -or $el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$t)) { break }
    $el = $walker.GetParent($el)
  }
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$o)) { $o.Select() }
  elseif ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$o)) { $o.Invoke() }
  elseif ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$o)) { $o.Toggle() }
  else { "sem padrao: $n"; continue }
  Start-Sleep -Seconds $espera
  $i++
  pwsh -NoProfile -File (Join-Path $PSScriptRoot "captura.ps1") -out "$sp\$prefixo-$i.png" | Out-Null
  "$n -> $prefixo-$i.png"
}



