<#
.SYNOPSIS
  scheduled-art-track-detect.ps1（発売後の配信音源の探し）を動かすタスクをタスクスケジューラに登録（または解除）する。

.DESCRIPTION
  「precure-datastars art track detect」を毎日 1 回動かす。6:00 の定時デプロイの前に DB に入れておくため、既定は 5:40。
  現在のユーザーの「ログオン中だけ実行」（管理者権限もパスワードの保存も要らない）で、
  スリープ中ならその時刻に起こして動かし（WakeToRun）、動けなかったときは次に使えるようになった時点で動く（StartWhenAvailable）。
  画面には出さず（-WindowStyle Hidden）、結果は %LOCALAPPDATA%\precure-datastars\art-track-detect.log に残る。
  同じ名前のタスクがあれば置き換える。

.PARAMETER At
  毎日動かす時刻。既定 05:40。

.PARAMETER Unregister
  タスクを解除する。

.EXAMPLE
  .\scripts\register-art-track-detect-task.ps1
.EXAMPLE
  .\scripts\register-art-track-detect-task.ps1 -Unregister
#>
[CmdletBinding()]
param(
    [string]$At = '05:40',
    [switch]$Unregister
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$taskName = 'precure-datastars art track detect'

if ($Unregister) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "解除しました: $taskName" -ForegroundColor Green
    return
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$script = Join-Path $PSScriptRoot 'scheduled-art-track-detect.ps1'
if (-not (Test-Path -LiteralPath $script)) { throw "scheduled-art-track-detect.ps1 がありません: $script" }

# PowerShell 7（pwsh）があればそれを、無ければ Windows PowerShell を使う。
$pwsh = Get-Command pwsh.exe -ErrorAction SilentlyContinue
$shell = if ($pwsh) { $pwsh.Source } else { (Get-Command powershell.exe).Source }
$principal = New-ScheduledTaskPrincipal -UserId ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name) `
    -LogonType Interactive -RunLevel Limited

$action = New-ScheduledTaskAction -Execute $shell `
    -Argument "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`"" `
    -WorkingDirectory $repoRoot
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -WakeToRun -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Minutes 20) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger (New-ScheduledTaskTrigger -Daily -At $At) `
    -Settings $settings -Principal $principal `
    -Description "毎日 $At に、発売から 21〜90 日の盤の配信音源（YouTube アートトラック）を探し、全トラックが合った盤だけ DB に書く（scripts/scheduled-art-track-detect.ps1）" `
    -Force | Out-Null
$info = Get-ScheduledTaskInfo -TaskName $taskName
Write-Host "登録しました: $taskName（次回 $($info.NextRunTime)）" -ForegroundColor Green
Write-Host "  記録: $(Join-Path $env:LOCALAPPDATA 'precure-datastars\art-track-detect.log')"
