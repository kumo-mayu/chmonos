# 再起動の直後に、拡張の検索用の読み込みの冷えた状態を測る（手順の正本は Program.cs の頭の cold の節）。
# 使い方（再起動の前に、Program.cs の頭の「再起動の前」を済ませておく）：
#   pwsh experiments/ExtensionLimitBench/cold-after-reboot.ps1 [-Store perf20k-ext] [-WaitMinutes 3]
# ログオンしてから WaitMinutes 分待ち（起動直後の裏の処理が静まるまで）、cachecheck cold → index cold → cachecheck warm-after を1回ずつ回す。
# 台のファイルを開く物（アプリ・ほかの計測）は、終わるまで動かさない。結果は results.jsonl と cold-<日時>.jsonl に書く。
param(
    [string]$Store = 'perf20k-ext',
    [int]$WaitMinutes = 3
)
$ErrorActionPreference = 'Stop'
$bench = Join-Path $PSScriptRoot 'bin/Release/net10.0/ExtensionLimitBench.exe'
$root = Join-Path $env:LOCALAPPDATA "Chmonos-sandboxes/$Store"
$out = Join-Path $PSScriptRoot 'results.jsonl'
$mine = Join-Path $PSScriptRoot ("cold-{0:yyyyMMdd-HHmm}.jsonl" -f (Get-Date))

$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
"起動した時刻: $boot（今 $(Get-Date)）"
if (((Get-Date) - $boot).TotalMinutes -gt 60) {
    Write-Warning '起動から1時間を超えている。台のファイルが温まっているかもしれない（冷えた回として使えるかは結果で判断する）'
}

$wait = [Math]::Max(0, $WaitMinutes * 60 - ((Get-Date) - $boot).TotalSeconds)
if ($wait -gt 0) {
    "裏の処理が静まるまで $([int]$wait) 秒待つ"
    Start-Sleep -Seconds $wait
}

foreach ($scene in @(@('cachecheck', 'cold'), @('index', 'cold'), @('cachecheck', 'warm-after'))) {
    "回す: $($scene -join ' ')"
    $line = & $bench $scene[0] $root $scene[1]
    Add-Content -Path $out -Value $line -Encoding utf8
    Add-Content -Path $mine -Value $line -Encoding utf8
    $line
}

"書いた: $mine"
