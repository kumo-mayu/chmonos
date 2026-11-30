# ExtensionLimitBench の起動と検索の場面を、1場面1プロセスで交互に回し、結果を results.jsonl に足す。
# 使い方（先に Program.cs の頭の make で値を書いておく）：
#   pwsh experiments/ExtensionLimitBench/run.ps1 [-Store perf20k-ext] [-Rounds 3]
# 「値が無い」場面は、写しの extensions フォルダを隣の <写し>-parked へ一時的に移して測り、終わったら戻す
# （同じ写しで有り・無しを交互に測るため。perf-measure の手順 4）
param(
    [string]$Store = 'perf20k-ext',
    [int]$Rounds = 3
)
$ErrorActionPreference = 'Stop'
$bench = Join-Path $PSScriptRoot 'bin/Release/net10.0/ExtensionLimitBench.exe'
$out = Join-Path $PSScriptRoot 'results.jsonl'
$root = Join-Path $env:LOCALAPPDATA "Chmonos-sandboxes/$Store"
$parked = "$root-parked"
$ext = Join-Path $root 'extensions'
$three = 'softa,softb,softc'

function Invoke-Scene([string]$api, [string]$hold, [string]$ns, [int]$passes, [string]$label, [int]$round) {
    $line = & $bench load $root $api $hold $ns $passes "$label#$round"
    Add-Content -Path $out -Value $line -Encoding utf8
    $line
}

for ($r = 1; $r -le $Rounds; $r++) {
    # 値が有る
    Invoke-Scene off none '-' 0 'with:off' $r
    Invoke-Scene on none '-' 0 'with:on' $r
    Invoke-Scene off search $three 0 'with:off+search-model' $r
    Invoke-Scene on search $three 50 'with:on+search-model+searched' $r
    Invoke-Scene on all $three 0 'with:on+all-model' $r
    Invoke-Scene on all 'softa' 0 'size1k:on+all' $r
    Invoke-Scene on all 's4k' 0 'size4k:on+all' $r
    Invoke-Scene on all 's16k' 0 'size16k:on+all' $r
    Invoke-Scene on search 's16k' 0 'size16k:on+search' $r
    Invoke-Scene on search 'softa' 0 'size1k:on+search' $r
    Invoke-Scene on all 'f64' 0 'fields64:on+all' $r
    Invoke-Scene on search 'f64' 0 'fields64:on+search' $r

    # 値が無い
    New-Item -ItemType Directory -Force $parked | Out-Null
    Move-Item $ext (Join-Path $parked 'extensions')
    try {
        Invoke-Scene off none '-' 0 'without:off' $r
        # 名前空間は渡すが none なので読まない（絞りの1回は、引く先が無いまま全件を回すだけ）
        Invoke-Scene on none $three 50 'without:on+searched' $r
    }
    finally {
        Move-Item (Join-Path $parked 'extensions') $ext
    }
}
