# Builds vawecui/manual.json from README.md, so the in-game manual (VAWE CUI) and the README never disagree.
# Run by the VaweCui build (BeforeBuild). Command rows come from the "### Building/Looking/Control/// commands/Build by hand" tables,
# guide pages from the other "###" parts of "## Commands", setting notes from the "## Settings" table.
param([string]$Readme = "$PSScriptRoot\..\README.md", [string]$Out = "$PSScriptRoot\..\vawecui\manual.json")

$lines = Get-Content -LiteralPath $Readme -Encoding UTF8
$commands = New-Object System.Collections.ArrayList
$guides = New-Object System.Collections.ArrayList
$settings = New-Object System.Collections.ArrayList
$h2 = ''; $h3 = ''; $guideText = $null

# Sample values for the <placeholders>, so every command has a runnable example
$samples = @{
  'file' = 'mytower'; 'listfile' = 'castle_town_pieces.txt'; 'script' = 'myscript.txt'; 'blocks' = 'rock-granite';
  'radius' = '10'; 'height' = '12'; 'size' = '10'; 'thickness' = '1'; 'mask' = 'air'; 'x' = '~0'; 'y' = '~0'; 'z' = '~0';
  'id' = '12'; 'ms' = '20'; 'x1' = '~0'; 'y1' = '~0'; 'z1' = '~0'; 'x2' = '~10'; 'y2' = '~10'; 'z2' = '~10'; 'job' = '#12'; 'n' = '3'; 'pattern' = 'stone'; 'amount' = '10'; 'degrees' = '90'; 'name' = 'mytower'
}

function Clean([string]$s) { return ($s -replace '\\\|', '|' -replace '`', '').Trim() }
function Example([string]$syntax) {
  $e = $syntax -replace '\s*\[[^\]]*\]', ''                     # drop [optional] parts
  $e = [regex]::Replace($e, '<([a-z0-9]+)>', { param($m) if ($samples.ContainsKey($m.Groups[1].Value)) { $samples[$m.Groups[1].Value] } else { $m.Value } })
  $e = $e -replace '\s+', ' '
  # "a|b|c" choices: take the first
  $e = [regex]::Replace($e, '(\S+?)\|\S+', { param($m) $m.Groups[1].Value })
  return $e.Trim()
}
function FlushGuide() {
  if ($script:guideText -ne $null -and $script:guideText.Trim().Length -gt 0) {
    [void]$script:guides.Add([ordered]@{ title = $script:h3; text = $script:guideText.Trim() })
  }
  $script:guideText = $null
}

foreach ($l in $lines) {
  if ($l -match '^## (.+)') { FlushGuide; $h2 = $Matches[1].Trim(); $h3 = ''; continue }
  if ($l -match '^### (.+)') { FlushGuide; $h3 = $Matches[1].Trim(); if ($h2 -eq 'Commands' -and $h3 -notin @('Building', 'Looking', 'Control', '// commands', 'Build by hand')) { $guideText = '' }; continue }

  if ($h2 -eq 'Commands' -and $h3 -in @('Building', 'Looking', 'Control', '// commands', 'Build by hand') -and $l -match '^\| `(/vawe|//)') {
    $cells = ($l.Trim().Trim('|') -split '(?<!\\)\|')
    if ($cells.Count -lt 2) { continue }
    $cmdCell = $cells[0]; $desc = Clean (($cells[1..($cells.Count - 1)]) -join '|')
    foreach ($m in [regex]::Matches($cmdCell, '`((?:/vawe|//)[^`]*)`')) {
      $syntax = Clean $m.Groups[1].Value
      [void]$commands.Add([ordered]@{ group = $h3; syntax = $syntax; text = $desc; example = (Example $syntax) })
    }
    continue
  }
  if ($guideText -ne $null) {
    if ($l -match '^\|---') { continue }
    $t = $l -replace '^\| ', '' -replace ' \|$', '' -replace ' \| ', ': ' -replace '`', '' -replace '\*\*', ''
    if ($t -eq '```') { continue }
    $guideText += $t + "`n"
    continue
  }
  if ($h2 -like 'Settings*' -and $l -match '^\| `([A-Za-z]+)`') {
    $cells = ($l.Trim().Trim('|') -split '(?<!\\)\|')
    if ($cells.Count -ge 3) { [void]$settings.Add([ordered]@{ name = (Clean $cells[0]); default = (Clean $cells[1]); text = (Clean (($cells[2..($cells.Count - 1)]) -join '|')) }) }
  }
}
FlushGuide

$json = [ordered]@{ source = 'README.md'; commands = $commands; guides = $guides; settings = $settings } | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Out), $json, (New-Object Text.UTF8Encoding $false))
Write-Host "manual.json: $($commands.Count) commands, $($guides.Count) guide pages, $($settings.Count) settings"
