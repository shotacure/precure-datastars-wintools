<#
.SYNOPSIS
  発売後の配信音源（YouTube アートトラック）の探し。PrecureDataStars.ArtTrackDetect を Release でビルドして動かす。

.DESCRIPTION
  タスクスケジューラから動かす（登録は register-art-track-detect-task.ps1。毎日 5:40、6:00 の定時デプロイの前）。
  発売から 21〜90 日の盤を YouTube Data API で探し、全トラックがそろって合った盤だけ DB に書く。サイトに出るのは次の本番デプロイ。
  書いた盤と曲のページの URL（ArtTrackDetect が「[queue] 」を頭に付けて出す行）は、検索エンジンへ手で送る URL の
  順番待ちの一覧（index-queue.json）に index-queue-add.ps1 で足す（理由「配信開始」）。

  経過はすべてログ（%LOCALAPPDATA%\precure-datastars\art-track-detect.log）に追記する。
  知らせること（「[notice] 」の行：合わないものがあって AMBIGUOUS にした盤・90 日を過ぎて NOT_FOUND にした盤・ユニットの上限で止めたこと）が
  あったときと、失敗したときは Windows の通知（トースト）を出す。

.PARAMETER DryRun
  DB に書かずに、見つけたものをログに出すだけにする（順番待ちにも足さない）。

.EXAMPLE
  .\scripts\scheduled-art-track-detect.ps1
.EXAMPLE
  .\scripts\scheduled-art-track-detect.ps1 -DryRun
#>
[CmdletBinding()]
param(
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$repoRoot = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $env:LOCALAPPDATA 'precure-datastars'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$logPath = Join-Path $logDir 'art-track-detect.log'
. (Join-Path $PSScriptRoot 'show-toast.ps1')
. (Join-Path $PSScriptRoot 'build-lock.ps1')

function Write-Log([string]$message) {
    $line = "{0}  {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $message
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    Write-Host $line
}

function Show-Notice([string]$title, [string]$body) {
    try { Show-Toast -Title $title -Body $body -Foot "記録: $logPath" }
    catch { Write-Log "通知を出せませんでした：$($_.Exception.Message)" }
}

$queuePrefix = '[queue] '
$noticePrefix = '[notice] '

Write-Log "=== 配信音源の探しを始めます$(if ($DryRun) { '（書き込まない）' }) ==="
$exitCode = 1
$output = @()
try {
    $project = Join-Path $repoRoot 'PrecureDataStars.ArtTrackDetect/PrecureDataStars.ArtTrackDetect.csproj'
    # 同じ時刻に始まるほかの定時のタスクとビルドが重ならないよう、ビルドの間だけ鍵を掛ける。
    Invoke-WithBuildLock {
        & dotnet build $project -c Release --nologo -v q *>&1 | ForEach-Object { Add-Content -LiteralPath $logPath -Value "    $_" -Encoding UTF8 }
    }
    if ($LASTEXITCODE -ne 0) { throw "ArtTrackDetect のビルドが失敗しました (exit $LASTEXITCODE)。" }
    $exe = Get-ChildItem -Path (Join-Path $repoRoot 'PrecureDataStars.ArtTrackDetect/bin/Release') -Filter 'PrecureDataStars.ArtTrackDetect.exe' -Recurse -File |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $exe) { throw 'ArtTrackDetect の exe が見つかりません。' }

    $toolArgs = @()
    if ($DryRun) { $toolArgs += '--dry-run' }
    Push-Location (Split-Path $exe.FullName)
    try {
        & $exe.FullName @toolArgs *>&1 | ForEach-Object {
            $line = "$_"
            $output += $line
            Add-Content -LiteralPath $logPath -Value "    $line" -Encoding UTF8
            $_
        }
        $exitCode = $LASTEXITCODE
    }
    finally { Pop-Location }
}
catch {
    $output += $_.Exception.Message
    Write-Log "失敗しました：$($_.Exception.Message)"
}

# 書いた盤と曲のページを、検索エンジンへ手で送る URL の順番待ちに足す（書き込まない試しのときは足さない）。
$urls = @($output | Where-Object { $_.StartsWith($queuePrefix) } | ForEach-Object { $_.Substring($queuePrefix.Length).Trim() })
if ($exitCode -eq 0 -and -not $DryRun -and $urls.Count -gt 0) {
    try {
        & (Join-Path $PSScriptRoot 'index-queue-add.ps1') -Reason '配信開始' @urls *>&1 |
            ForEach-Object { Add-Content -LiteralPath $logPath -Value "    $_" -Encoding UTF8 }
        Write-Log "順番待ちに $($urls.Count) 本を渡しました。"
    }
    catch { Write-Log "順番待ちに足せませんでした：$($_.Exception.Message)" }
}
Write-Log "=== 配信音源の探しを終えました（終了コード $exitCode） ==="

$notices = @($output | Where-Object { $_.StartsWith($noticePrefix) } | ForEach-Object { $_.Substring($noticePrefix.Length) })
if ($exitCode -ne 0) {
    $last = ($output | Select-Object -Last 1)
    Show-Notice '配信音源の探しが失敗しました' ("{0}　{1}" -f (Get-Date -Format 'M/d HH:mm'), $last)
    exit 1
}
if ($notices.Count -gt 0) {
    Show-Notice "配信音源の探し：知らせることが $($notices.Count) 件" ($notices -join "`n")
}
