#requires -Version 7
<#
  Chmonos のプラグインのいちばん小さな見本（docs/spec/plugin-manifest.md・plugin-launch.md・plugins-menu.md・plugin-menu-ask.md）。

  動かすと：
    1. 動いている Chmonos を探す（%LOCALAPPDATA%\Chmonos.Shared\running\*.json。2つ以上なら -Store で保存先を選ぶ）
    2. 自分の manifest（名前・権限・メニュー・起動のしかた）を送る
       - 初回（トークンが控えに無い・使えない時）：POST /v1/clients/request に manifest を送る。
         Chmonos に「APIの利用の許可」の窓が出て、許されるとトークンを受け取り、
         %LOCALAPPDATA%\ChmonosPluginSample\tokens.json に保存先ごとに控える（メニューと起動もこの窓でまとめて許される。
         同じ名前の別のソフトの分も並べて持つ）
       - 2回目から：控えたトークンで PUT /v1/clients/me/manifest に同じ manifest を送る。
         同じなら 200 で黙って通り、変わった所があれば 202 で Chmonos が人に聞く。
         別の場所の pwsh・台本の物なら 409 otherProgram で断られるので、そのトークンは残したまま許可を求め直す
    3. 商品の右クリックと複数選択の帯の「プラグイン ▸ Chmonos の見本」の項目が押されるのを待ち、
       押されたら次をして、結果を Chmonos の下の帯に返す
       - 「商品名をコピー」：選んだ商品の名前を1行ずつクリップボードへ
       - 「IDを表示」：商品 ID をこの窓に出す
    4. 止める時（Ctrl+C など）は POST /v1/plugin/bye で終わる事を知らせる。
       知らせないと、最後に取りに来てから60秒は応答中のままで、その間に押された項目は起動されずに積まれる

  Chmonos から起動される事：manifest の launch に、この台本を動かす引数（-NoProfile -File <この台本の絶対パス>）を入れてある。
  許すと、項目を押した時にこのソフトが動いていなければ Chmonos が pwsh でこの台本を起動する。
  トークンは引数にも環境変数にも載らないので、自分の控え（tokens.json）から読む。普通に動かした時と同じに動く。

  使い方： pwsh -File ChmonosPluginSample.ps1 [-Store <保存先のフォルダ>]
  例：     pwsh -File tools/plugin-sample/ChmonosPluginSample.ps1
#>
param([string]$Store)

$ErrorActionPreference = 'Stop'
# 出力をファイルへ向けたとき、既定の文字コード（日本語の Windows では Shift_JIS）で書かれて化けたので UTF-8 に決める
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Name = 'Chmonos の見本'
$TokenFile = Join-Path $env:LOCALAPPDATA 'ChmonosPluginSample\tokens.json'

# 起動の引数。Chmonos が起動する時は、許した時に接続から引いた pwsh の exe にこの引数を渡す。
# 台本のパスは絶対パスで書く（作業フォルダは exe のフォルダになるため）。-Store を指定されていたら引き継ぐ
$LaunchArgs = @('-NoProfile', '-File', $PSCommandPath)
if ($Store) { $LaunchArgs += @('-Store', $Store) }
# 配列は ConvertTo-Json に渡すと要素が1つでもほどけず、空でも null にならない形で書くため、1要素ずつ文字列にして自分でつなぐ
$LaunchArgsJson = '[' + (($LaunchArgs | ForEach-Object { ConvertTo-Json -InputObject ([string]$_) -Compress }) -join ',') + ']'

# 宣言する manifest。JSON は文字列で書く（ConvertTo-Json は空の配列を null にし、要素が1つの配列をほどくので）。
# 起動の度に同じ物を送ってよい（同じなら聞かれない）。scopes が空なら読み取りだけ
$Manifest = @"
{ "manifestVersion": 1,
  "name": "$Name",
  "version": "0.2.0",
  "scopes": [],
  "menu": { "items": [
    { "id": "copy-names", "label": "商品名をコピー", "where": ["item", "selection"], "needs": ["name"] },
    { "id": "show-ids", "label": "IDを表示", "where": ["item", "selection"] },
    { "id": "pick-package", "label": "unitypackageを選んで表示", "where": ["item"],
      "ask": [ { "id": "pkg", "type": "unityPackage" }, { "id": "note", "type": "text", "label": "メモ", "maxLength": 40 } ] }
  ]},
  "launch": { "args": $LaunchArgsJson } }
"@

function Find-Chmonos {
    $dir = Join-Path $env:LOCALAPPDATA 'Chmonos.Shared\running'
    # 落ちた Chmonos の札が残ることがあるので、プロセスが動いていて始まった時刻が合う物だけ使う
    $alive = Get-ChildItem (Join-Path $dir '*.json') -ErrorAction SilentlyContinue |
        ForEach-Object { Get-Content $_ -Raw | ConvertFrom-Json } |
        Where-Object {
            $p = Get-Process -Id $_.processId -ErrorAction SilentlyContinue
            $p -and $_.port -and [math]::Abs(($p.StartTime - ([datetimeoffset]$_.startedAt).LocalDateTime).TotalSeconds) -le 1
        }
    if ($Store) { $alive = $alive | Where-Object { $_.storeRoot -eq $Store } }
    $list = @($alive)
    if ($list.Count -gt 1) { throw "Chmonos が $($list.Count) つ動いています。-Store で保存先を選んでください：$($list.storeRoot -join ' / ')" }
    if ($list.Count -eq 0) { return $null }
    return $list[0]
}

function Send-Json([string]$Uri, [string]$Method, [hashtable]$Headers, [string]$Json) {
    Invoke-RestMethod $Uri -Method $Method -Headers $Headers -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($Json))
}

# 控えの形は { 保存先: [トークン, …] }（SDK の sdk/python/chmonos.py・sdk/csharp/ChmonosClient.cs と同じ）。
# 同じ名前の別のソフト（置き場所の違う同じ台本など）のトークンも並ぶ。前の形（保存先ごとに1つの文字列）も読む
function Read-Tokens {
    if (-not (Test-Path $TokenFile)) { return @{} }
    try { $read = Get-Content $TokenFile -Raw | ConvertFrom-Json -AsHashtable } catch { return @{} }
    if ($read -isnot [hashtable]) { return @{} }
    return $read
}

function Get-TokensHere($StoreRoot) {
    return @((Read-Tokens)[$StoreRoot] | Where-Object { $_ -is [string] -and $_ })
}

# 書く直前に読み直す（同じ名前の別のソフトが間に足したトークンを消さない）。
# JSON は自分でつなぐ（ConvertTo-Json は要素が1つ・空の配列の形を崩すことがあるため。docs/dev/powershell.md）
function Update-Tokens($StoreRoot, [string[]]$Remove, [string]$Add) {
    $tokens = Read-Tokens
    $here = @(Get-TokensHere $StoreRoot | Where-Object { $_ -notin $Remove -and $_ -ne $Add })
    if ($Add) { $here += $Add }
    $tokens[$StoreRoot] = $here
    $json = '{' + (($tokens.Keys | ForEach-Object {
        $list = @($tokens[$_] | Where-Object { $_ -is [string] -and $_ } | ForEach-Object { ConvertTo-Json -InputObject ([string]$_) -Compress })
        (ConvertTo-Json -InputObject ([string]$_) -Compress) + ':[' + ($list -join ',') + ']'
    }) -join ',') + '}'
    New-Item -ItemType Directory -Force (Split-Path $TokenFile) | Out-Null
    Set-Content $TokenFile $json -Encoding utf8
}

# 誤りの答えの code（本文の JSON。読めなければ null）
function Get-ErrorCode($ErrorRecord) {
    try { return ($ErrorRecord.ErrorDetails.Message | ConvertFrom-Json).code } catch { return $null }
}

# トークンを返す。控えがあれば、それで manifest を送り直す（2回目から）。
# 控えが無い・使えない（401・403）・どれも別のソフトの物（409 otherProgram）のときと -Fresh のときは、窓で許してもらって取り直す（初回）
function Get-Token($Base, $StoreRoot, [switch]$Fresh) {
    $dead = @()
    if (-not $Fresh) {
        foreach ($token in Get-TokensHere $StoreRoot) {
            try {
                $sent = Send-Json "$Base/v1/clients/me/manifest" Put @{ Authorization = "Bearer $token" } ('{"manifest":' + $Manifest + '}')
            }
            catch {
                $status = $_.Exception.Response.StatusCode.value__
                # 同じ名前の別のソフト（置き場所が変わる前のこの台本も）のトークン：飛ばすだけで消さない
                # （消すと相手が次に動いた時に同じ事が起き、互いに許可の窓を出し合う）
                if ($status -eq 409 -and (Get-ErrorCode $_) -eq 'otherProgram') { continue }
                # 取り消された（401）・古い形のトークン（403 clientTokenRequired）：控えから捨てて次を試す。ほかの誤りは上へ
                if ($status -ne 401 -and $status -ne 403) { throw }
                $dead += $token
                continue
            }
            if ($dead) { Update-Tokens $StoreRoot $dead $null }
            # 200 は同じ（または聞かずに通る変更）。202 は変わった所があり Chmonos が人に聞いている（許すまでは前の内容のまま）
            if ($sent.state -eq 'pending') { Write-Host 'Chmonos の許可の窓で、変わった所を確かめて［許可］を押してください（許すまでは前の内容のままです）。' }
            elseif ($sent.state -eq 'denied') { Write-Host 'manifest の変更は反映されませんでした（もう一度動かすと聞き直されます）。' }
            return $token
        }
        if ($dead) {
            Update-Tokens $StoreRoot $dead $null
            Write-Host '控えたトークンが使えません。もう一度許可を求めます。'
        }
    }

    Write-Host 'Chmonos に許可を求めています。Chmonos の窓で［許可］を押してください。'
    # 初回は窓を必ず出す（トークンの無い求めを黙って通さないため）ので、manifest が前と同じでも聞かれる。
    # 置き場所を変えた後なら、窓で前のソフトと置き換えるか、別のソフトとして許すかを選ぶ
    $ask = Send-Json "$Base/v1/clients/request" Post @{} ('{"manifest":' + $Manifest + '}')
    do {
        $result = Send-Json "$Base/v1/clients/request/result" Post @{} ('{"requestId":"' + $ask.requestId + '","wait":25}')
    } while ($result.state -eq 'pending')
    if ($result.state -ne 'approved') { throw "許可されませんでした（$($result.state)）。" }
    # 起動の行が引けないとき（launch が unavailable）は、押した時に自分で起動してもらう事になる
    if ($result.launch -eq 'unavailable') { Write-Host 'この Chmonos からは起動できません。項目を使うときは、この台本を自分で動かしてください。' }

    Update-Tokens $StoreRoot @() $result.token
    return $result.token
}

function Invoke-Item($Event) {
    $items = @($Event.menu.items)
    switch ($Event.menu.id) {
        'copy-names' {
            Set-Clipboard -Value ($items | ForEach-Object { $_.name })
            return "$($items.Count) 件の商品名をコピーしました"
        }
        'show-ids' {
            $ids = ($items | ForEach-Object { $_.itemId }) -join ', '
            Write-Host "IDを表示：$ids"
            return "$($items.Count) 件の ID をツールの窓に出しました"
        }
        'pick-package' {
            # 押した時に Chmonos が聞き、OK の時だけ届く（answers は ask の id ごと。docs/spec/plugin-menu-ask.md）
            $package = $Event.menu.answers.pkg
            Write-Host "選んだ unitypackage：$($package.entry)（メモ：$($Event.menu.answers.note)）"
            return "$($package.entry) をツールの窓に出しました"
        }
        default { return "知らない項目です：$($Event.menu.id)" }
    }
}

# 終わる時の bye を送る先。つながっている間だけ入る
$script:Bye = $null

try {
    while ($true) {
        $chmonos = Find-Chmonos
        if (-not $chmonos) {
            Write-Host 'Chmonos が見つかりません（起動して、設定の「APIを使う」をオンにしてください）。10秒後に探し直します。'
            Start-Sleep -Seconds 10
            continue
        }

        $base = "http://127.0.0.1:$($chmonos.port)"
        try {
            $token = Get-Token $base $chmonos.storeRoot
            $headers = @{ Authorization = "Bearer $token" }
            $script:Bye = @{ Uri = "$base/v1/plugin/bye"; Headers = $headers }
            Write-Host "つながりました：$($chmonos.storeRoot)（ポート $($chmonos.port)）。Ctrl+C で止めます。"

            $after = 0; $epoch = ''
            while ($true) {
                $answer = Invoke-RestMethod "$base/v1/plugin/events?after=$after&wait=30&epoch=$epoch" -Headers $headers
                # Chmonos が起動し直した：通番が数え直されたので、manifest を送り直す（同じ内容なら聞かれない）
                if ($answer.reset -and $epoch) { break }
                foreach ($event in @($answer.events | Where-Object kind -eq 'menu')) {
                    $ok = $true
                    try { $message = Invoke-Item $event } catch { $ok = $false; $message = "失敗しました：$($_.Exception.Message)" }
                    $result = @{ ok = $ok; message = $message; epoch = $answer.epoch } | ConvertTo-Json -Compress
                    Send-Json "$base/v1/plugin/events/$($event.seq)/result" Post $headers $result | Out-Null
                    Write-Host "$($event.menu.id)：$message"
                }
                $after = $answer.last; $epoch = $answer.epoch
            }
        }
        catch {
            $status = $_.Exception.Response.StatusCode.value__
            if ($status -eq 401) {
                # つながっている間に許可を取り消された：控えたトークンを捨てて求め直す
                Write-Host '許可が取り消されていました。もう一度求めます。'
                $null = Get-Token $base $chmonos.storeRoot -Fresh
            }
            elseif ($status) {
                # manifest が断られた（400・409 など）：直さないと続けられないので止める
                throw "Chmonos に断られました（$status）：$($_.Exception.Message)"
            }
            else {
                # Chmonos が閉じた・API が止まった：探し直す
                Write-Host "Chmonos とつながりませんでした（$($_.Exception.Message)）。5秒後に探し直します。"
                Start-Sleep -Seconds 5
            }
        }
    }
}
finally {
    # Ctrl+C・誤り・どの終わり方でも、終わる事を知らせる。送れなくても（Chmonos が先に閉じた）構わない
    if ($script:Bye) {
        try { Invoke-RestMethod $script:Bye.Uri -Method Post -Headers $script:Bye.Headers -TimeoutSec 3 | Out-Null } catch { }
    }
}
