# 控え（キャッシュ）の試作の場面を、1場面1プロセスで交互に回し、結果を results.jsonl に足す（形は SearchCacheProto.cs の頭）。
# 使い方（先に Program.cs の頭の make で値を書いておく）：
#   pwsh experiments/ExtensionLimitBench/run-cache.ps1 [-Store perf20k-ext] [-Rounds 3] [-Changed 2000]
# 温まった状態の比べ：本物の読み込み（index）・照らす列挙（cacheenum）・控えを信じる（cacheread）・照らす（cachecheck）。
# 最後に、softa の値のファイル -Changed 個の日時だけを進めて（中身は同じ）、違う物だけ開く時の cachecheck を測り、控えを作り直す。
# 冷えた状態は再起動しないと測れない。手順は Program.cs の頭（cold の節）
param(
    [string]$Store = 'perf20k-ext',
    [int]$Rounds = 3,
    [int]$Changed = 2000
)
$ErrorActionPreference = 'Stop'
$bench = Join-Path $PSScriptRoot 'bin/Release/net10.0/ExtensionLimitBench.exe'
$out = Join-Path $PSScriptRoot 'results.jsonl'
$root = Join-Path $env:LOCALAPPDATA "Chmonos-sandboxes/$Store"

function Invoke-Bench([string[]]$arguments) {
    $line = & $bench @arguments
    Add-Content -Path $out -Value $line -Encoding utf8
    $line
}

Invoke-Bench @('cachemake', $root, 'warm-make')
Invoke-Bench @('cacheverify', $root)
for ($r = 1; $r -le $Rounds; $r++) {
    Invoke-Bench @('index', $root, "cache-compare:index#$r")
    Invoke-Bench @('cacheenum', $root, "warm#$r")
    Invoke-Bench @('cacheread', $root, "warm#$r")
    Invoke-Bench @('cachecheck', $root, "warm#$r")
}

# 違う物が混じった時：日時だけ進める（中身は同じなので台の値は変わらない）
$files = Get-ChildItem (Join-Path $root 'extensions/softa/items') -Filter '*.json' | Where-Object Name -notlike '*.memo.json' | Select-Object -First $Changed
$now = [DateTime]::UtcNow
foreach ($file in $files) { $file.LastWriteTimeUtc = $now }
Invoke-Bench @('cachecheck', $root, "changed$Changed")
Invoke-Bench @('cacheverify', $root)
Invoke-Bench @('cachemake', $root, 'remake')
