param(
  [Parameter(Mandatory = $true)]
  [string]$SteamCmdPath,
  [Parameter(Mandatory = $true)]
  [string]$WorkshopRoot,
  [Parameter(Mandatory = $true)]
  [string]$AppId,
  [Parameter(Mandatory = $true)]
  [string[]]$ModIds,
  [int]$MaxAttempts = 3
)

$ErrorActionPreference = 'Stop'

function Test-WorkshopItemDownloaded {
  param([string]$ItemId)

  $itemPath = Join-Path $WorkshopRoot $ItemId
  if (-not (Test-Path -LiteralPath $itemPath -PathType Container)) {
    return $false
  }

  $file = Get-ChildItem -LiteralPath $itemPath -File -Recurse -ErrorAction SilentlyContinue |
    Select-Object -First 1
  return $null -ne $file
}

if (-not (Test-Path -LiteralPath $SteamCmdPath -PathType Leaf)) {
  throw "SteamCMD executable not found: $SteamCmdPath"
}
if ($MaxAttempts -lt 1) {
  throw 'MaxAttempts must be at least 1'
}

New-Item -ItemType Directory -Force -Path $WorkshopRoot | Out-Null
$tempDirectory = Join-Path $env:RUNNER_TEMP "workshop-download-$PID"
New-Item -ItemType Directory -Force -Path $tempDirectory | Out-Null

try {
  for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
    $missingIds = @($ModIds | Where-Object { -not (Test-WorkshopItemDownloaded $_) })
    if ($missingIds.Count -eq 0) {
      Write-Host 'All requested Workshop items are present.'
      return
    }

    Write-Host "Workshop download attempt $attempt/$MaxAttempts; missing items: $($missingIds -join ', ')"
    $commands = @('login anonymous')
    foreach ($id in $missingIds) {
      $commands += "workshop_download_item $AppId $id validate"
    }
    $commands += 'quit'
    $scriptPath = Join-Path $tempDirectory "steam_script-$attempt.txt"
    $commands | Set-Content -LiteralPath $scriptPath -Encoding ascii

    $output = & $SteamCmdPath +runscript $scriptPath 2>&1
    $steamCmdExitCode = $LASTEXITCODE
    $global:LASTEXITCODE = 0
    if ($steamCmdExitCode -ne 0) {
      Write-Warning "SteamCMD exited with code $steamCmdExitCode; checking downloaded files."
    }

    $remainingIds = @($missingIds | Where-Object { -not (Test-WorkshopItemDownloaded $_) })
    if ($steamCmdExitCode -ne 0 -or $remainingIds.Count -gt 0) {
      $output | Select-Object -Last 40 | ForEach-Object { Write-Host $_ }
    }
    if ($remainingIds.Count -eq 0) {
      Write-Host 'All requested Workshop items are present.'
      return
    }

    if ($attempt -lt $MaxAttempts) {
      Start-Sleep -Seconds (10 * $attempt)
    }
  }

  $missingIds = @($ModIds | Where-Object { -not (Test-WorkshopItemDownloaded $_) })
  if ($missingIds.Count -gt 0) {
    throw "Workshop items still missing after $MaxAttempts attempts: $($missingIds -join ', ')"
  }

  Write-Host 'All requested Workshop items are present.'
}
finally {
  Remove-Item -LiteralPath $tempDirectory -Recurse -Force -ErrorAction SilentlyContinue
}
