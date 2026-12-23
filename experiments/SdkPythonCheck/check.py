"""chmonos.py の「よく使う物」の関数を一通り呼ぶ（Program.cs が立てた作り物の API に当てる）。

引数：API の URL（127.0.0.1）・トークンの控えのファイル（一時フォルダ）・chmonos.py のあるフォルダ。
動いている Chmonos を探さない（base_url を渡す）。トークンは渡された一時の控えにだけ書く
"""

import http.server
import json
import os
import sys
import threading

base_url, token_file, sdk_dir = sys.argv[1], sys.argv[2], sys.argv[3]
sys.path.insert(0, sdk_dir)
import chmonos  # noqa: E402

ITEMS = ["9600501", "9600502", "9600503", "9600504", "9600505"]
AVATAR = "9600510"
NS = "sdk-check"
results = []


def check(name, ok):
    results.append((name, bool(ok)))
    print("{} {}".format("OK  " if ok else "NG  ", name))


manifest = chmonos.Manifest("作り物のSDKの確かめ", scopes=["edit", "organize", "unity", "open"], namespace=NS)
# トークンの控えのフォルダ名（C# の SdkCsharpClientTests と同じ期待値。両言語で同じフォルダになる）
FOLDERS = {
    "作り物の道具": "作り物の道具-71d9556a",
    "a:b": "a_b-6783a31e",
    "a?b": "a_b-c2a7b64a",
    "CON.tool": "CON_tool-79ff6cc9",
    "..": "__-5ec1f7e7",
    "abc. ": "abc_ -df7f2436",
    "My Tool": "My Tool-2f28f300",
}
for name, folder in FOLDERS.items():
    check("控えのフォルダ名 {!r}".format(name), chmonos._token_folder_name(name) == folder)

# 控えに別の保存先のトークンがあっても、書き足す時に消さない（一時ファイルに書いて置き換える）
with open(token_file, "w", encoding="utf-8") as f:
    json.dump({"作り物の別の保存先": "fake-token-other"}, f)
client = chmonos.Chmonos.connect(manifest, base_url=base_url, token_file=token_file, log=None)
with open(token_file, encoding="utf-8") as f:
    saved = json.load(f)
check("控えの書き足し（前の保存先を残し・一時ファイルを残さない）",
      saved.get("作り物の別の保存先") == "fake-token-other" and saved.get(base_url)
      and not [n for n in os.listdir(os.path.dirname(token_file)) if n.endswith(".tmp")])
check("manifest_state（初回の許し）", client.manifest_state == "approved")
again = chmonos.Chmonos.connect(manifest, base_url=base_url, token_file=token_file, log=None)
check("manifest_state（同じ manifest の送り直し）", again.manifest_state == "approved")
again.close()

# ページ送り
listed = client.fetch_all("/v1/items?sort=id", page_size=2)
check("fetch_all（GET・2件ずつ）", [i["id"] for i in listed] == ITEMS + [AVATAR])
check("fetch_all（POST・2件ずつ）", len(client.fetch_all("/v1/search", {"where": {"text": "上着"}}, page_size=2)) == 5)
check("search_all", len(client.search_all({"text": "上着"})) == 5)
check("search_all（max）", len(client.search_all({"text": "上着"}, sort=[{"field": "id", "order": "desc"}], max=3)) == 3)
check("list_items", len(client.list_items()) == 6)
check("list_items（max）", len(client.list_items(sort="name", max=2)) == 2)

# 商品
batch = client.get_items([ITEMS[0], "9600599"])
check("get_items", len(batch["items"]) == 1 and batch["missing"] == ["9600599"])
check("get_item", client.get_item(ITEMS[0])["name"] == "作り物の上着1")
check("set_favorite", client.set_favorite(ITEMS[0])["isFavorite"] is True)
check("set_hidden", client.set_hidden(ITEMS[1])["isHidden"] is True)
check("set_memo", client.set_memo(ITEMS[0], "作り物のメモ")["memo"] == "作り物のメモ")
check("add_tag", [t["top"] for t in client.add_tag(ITEMS[0], "作り物")["userTags"]] == ["作り物"])
check("remove_tag", client.remove_tag(ITEMS[0], "作り物")["userTags"] == [])
check("set_attributes", client.set_attributes(ITEMS[0], {"かわいさ": 80})["attributes"]["かわいさ"] == 80)
check("add_avatar", any(a["avatarId"] == AVATAR for a in client.add_avatar(ITEMS[0], AVATAR)["compatibleAvatars"]))
check("remove_avatar", not any(a["avatarId"] == AVATAR for a in client.remove_avatar(ITEMS[0], AVATAR)["compatibleAvatars"]))
check("mark_used", client.mark_used(ITEMS[0]) is None)
check("get_description", isinstance(client.get_description(ITEMS[0]), dict))
check("show_item", client.show_item(ITEMS[0]) is None)
try:
    client.reveal_item(ITEMS[0])
    check("reveal_item", False)
except chmonos.ChmonosError as e:
    # 作り物の口はエクスプローラで開けない（503 revealUnavailable）。道と許可が通った事だけを見る
    check("reveal_item（作り物では revealUnavailable）", e.code == "revealUnavailable")

# 一覧
check("list_user_tags", [t["name"] for t in client.list_user_tags()] == ["作り物"])
check("list_attributes", any(a["name"] == "かわいさ" for a in client.list_attributes()))
check("list_avatars", [a["id"] for a in client.list_avatars()] == [AVATAR])
check("get_avatar", client.get_avatar(AVATAR)["id"] == AVATAR)
shops = client.list_shops()
check("list_shops", isinstance(shops, list))
if shops:
    check("get_shop", client.get_shop(shops[0]["key"])["key"] == shops[0]["key"])
else:
    try:
        client.get_shop("no-such-shop")
        check("get_shop", False)
    except chmonos.ChmonosError as e:
        check("get_shop（無いショップは 404）", e.status == 404)

# 改変と確認の窓
made = client.create_modification(AVATAR, "作り物の改変")
check("create_modification", made["name"] == "作り物の改変")
added = client.add_modification_item(made["id"], ITEMS[0])
check("add_modification_item", [m["itemId"] for m in added["members"]] == [ITEMS[0]])
check("list_modifications", [m["id"] for m in client.list_modifications()] == [made["id"]])
check("get_modification", client.get_modification(made["id"], include_detached=True)["id"] == made["id"])
done = client.delete_modifications([made["id"]])
check("delete_modifications（窓で許して done）", done["state"] == "done" and client.list_modifications() == [])
try:
    client.wait_confirm("00000000000000000000000000000000")
    check("wait_confirm", False)
except chmonos.ChmonosError as e:
    check("wait_confirm（知らない ID は 404）", e.status == 404 and e.code == "confirmNotFound")
try:
    client.cancel_confirm("00000000000000000000000000000000")
    check("cancel_confirm", False)
except chmonos.ChmonosError as e:
    check("cancel_confirm（知らない ID は 404）", e.status == 404)

# Unity へ送る
ended = client.send_to_unity(ITEMS[0], wait=True)
check("send_to_unity（wait）・wait_send", ended["state"] == "imported")
started = client.send_to_unity(ITEMS[1])
check("send_to_unity", started["state"] == "sending")
check("cancel_send", client.cancel_send(started["sendId"])["state"] == "stopped")
try:
    client.send_modification_to_unity("mod-0000")
    check("send_modification_to_unity", False)
except chmonos.ChmonosError as e:
    check("send_modification_to_unity（無い改変は 404）", e.status == 404)

# 拡張の欄・変化
written = client.write_extensions(NS, [{"target": "items", "key": ITEMS[0], "values": {"note": "作り物の値"}}])
check("write_extensions", len(written["written"]) == 1)
check("get_extension_values", client.get_extension_values(NS, "items", ITEMS[0])["values"]["note"] == "作り物の値")
check("get_extension_values（global）", client.get_extension_values(NS, "global")["target"] == "global")
try:
    client.write_extensions(NS, [{"target": "items", "key": ITEMS[0], "values": {"unknown": 1}}])
    check("write_extensions（誤り）", False)
except chmonos.ChmonosError as e:
    check("write_extensions（誤りは errors に1件ずつ）", e.code == "invalidBatch" and e.errors[0]["code"] == "unknownField")
# send_raw：ETag・If-Match・If-None-Match を状態で受ける
raw_path = "/v1/items/{}/extensions/{}".format(ITEMS[0], NS)
read = client.send_raw("GET", raw_path)
etag = read.header("ETag")
check("send_raw（ETag を読む）", read.status == 200 and etag and read.body["values"]["note"] == "作り物の値")
check("send_raw（If-None-Match は 304）", client.send_raw("GET", raw_path, headers={"If-None-Match": etag}).status == 304)
first = client.send_raw("PUT", raw_path, {"values": {"note": "2回目"}}, headers={"If-Match": etag})
stale = client.send_raw("PUT", raw_path, {"values": {"note": "3回目"}}, headers={"If-Match": etag})
check("send_raw（読んだ ETag で書けて、古い If-Match は 412）", first.status == 200 and stale.status == 412 and stale.body.get("code"))
try:
    client.send_raw("GET", raw_path, headers={"authorization": "Bearer x"})
    check("send_raw（Authorization を断る）", False)
except ValueError:
    check("send_raw（Authorization を断る）", True)
changes = client.get_changes()
check("get_changes", changes["sequence"] > 0)
check("get_changes（since・epoch）", client.get_changes(changes["sequence"], changes["epoch"])["reload"] is False)

# 通信先の守り：外の URL を道に渡しても送らない・転送に従わない
for bad in ["http://example.invalid/v1/items", "//example.invalid/v1/items", "/\\example.invalid/v1/items", "v1/items"]:
    try:
        client.get(bad)
        check("道の確かめ {}".format(bad), False)
    except ValueError:
        check("道の確かめ（送らずに断る） {}".format(bad), True)

client.close()


def _stub(answer):
    """127.0.0.1 の空いたポートで、来た要求を数えて answer(handler) で答える作り物の口。"""
    seen = []

    class Handler(http.server.BaseHTTPRequestHandler):
        def _any(self):
            seen.append(self.headers.get("Authorization"))
            # 本文を読まずに答えて閉じると、Windows は送り途中の接続を切り（10053）、SDK が答えを読む前に誤りになる事がある
            length = int(self.headers.get("Content-Length") or 0)
            if length:
                self.rfile.read(length)
            answer(self)

        do_GET = do_POST = do_PUT = _any

        def log_message(self, *args):
            pass

    server = http.server.HTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server, "http://127.0.0.1:{}".format(server.server_address[1]), seen


def _ok(handler):
    handler.send_response(200)
    handler.send_header("Content-Type", "application/json")
    handler.end_headers()
    handler.wfile.write(b'{"state":"approved"}')


target, target_url, target_seen = _stub(_ok)


def _redirect(handler):
    handler.send_response(302)
    handler.send_header("Location", target_url + handler.path)
    handler.send_header("Content-Length", "0")
    handler.end_headers()


source, source_url, source_seen = _stub(_redirect)
redirect_tokens = os.path.join(os.path.dirname(token_file), "redirect-tokens.json")
with open(redirect_tokens, "w", encoding="utf-8") as f:
    json.dump({source_url: "fake-token-0123456789"}, f)
try:
    chmonos.Chmonos.connect(manifest, base_url=source_url, token_file=redirect_tokens, log=None)
    check("転送に従わない", False)
except chmonos.ChmonosError as e:
    check("転送に従わず 302 の誤り・転送先へ送らない", e.status == 302 and len(source_seen) == 1 and target_seen == [])
source.shutdown()
target.shutdown()


# 許しの口が無い古い Chmonos（どの道も code の無い 404）
def _not_found(handler):
    handler.send_response(404)
    handler.send_header("Content-Length", "0")
    handler.end_headers()


old, old_url, _ = _stub(_not_found)
try:
    chmonos.Chmonos.connect(manifest, base_url=old_url, token_file=os.path.join(os.path.dirname(token_file), "old-tokens.json"), log=None)
    check("古い Chmonos", False)
except chmonos.ChmonosError as e:
    check("古い Chmonos は chmonosTooOld（SDK_VERSION {}）".format(chmonos.SDK_VERSION),
          e.code == "chmonosTooOld" and "v" + chmonos.SDK_VERSION in str(e))
old.shutdown()


# v1.2.0 の形：トークンの合わない要求（トークンなしも）は道を選ぶ前に 401 unauthorized
def _unauthorized(handler):
    data = b'{"title":"unauthorized","code":"unauthorized"}'
    handler.send_response(401)
    handler.send_header("Content-Type", "application/problem+json")
    handler.send_header("Content-Length", str(len(data)))
    handler.end_headers()
    handler.wfile.write(data)


v12, v12_url, _ = _stub(_unauthorized)
v12_tokens = os.path.join(os.path.dirname(token_file), "v12-tokens.json")
for label in ("控え無し", "控え有り"):
    if label == "控え有り":
        with open(v12_tokens, "w", encoding="utf-8") as f:
            json.dump({v12_url: "fake-token-0123456789"}, f)
    try:
        chmonos.Chmonos.connect(manifest, base_url=v12_url, token_file=v12_tokens, log=None)
        check("v1.2.0 の形（{}）".format(label), False)
    except chmonos.ChmonosError as e:
        check("v1.2.0 の形は chmonosTooOld（{}）".format(label), e.code == "chmonosTooOld")
v12.shutdown()

# ページ送りで前と同じ続きの印が返ったら止める
def _same_cursor(handler):
    data = b'{"state":"approved","items":[1],"nextCursor":"same"}'
    handler.send_response(200)
    handler.send_header("Content-Type", "application/json")
    handler.send_header("Content-Length", str(len(data)))
    handler.end_headers()
    handler.wfile.write(data)


loop, loop_url, loop_seen = _stub(_same_cursor)
loop_tokens = os.path.join(os.path.dirname(token_file), "loop-tokens.json")
with open(loop_tokens, "w", encoding="utf-8") as f:
    json.dump({loop_url: "fake-token-0123456789"}, f)
looping = chmonos.Chmonos.connect(manifest, base_url=loop_url, token_file=loop_tokens, log=None)
try:
    looping.fetch_all("/v1/items")
    check("fetch_all（同じ続きの印）", False)
except chmonos.ChmonosError as e:
    check("fetch_all（同じ続きの印で止まる）", e.code == "cursorRepeated" and len(loop_seen) == 3)
looping._closed = True
loop.shutdown()


# 控えの複数：同じ名前の別のソフトのトークン（409 otherProgram）は飛ばすだけで消さず、使えない物（401）は捨てる
def _shared(handler):
    token = (handler.headers.get("Authorization") or "")[len("Bearer "):]
    if handler.command == "PUT" and token == "other-token":
        status, data = 409, b'{"title":"other","code":"otherProgram"}'
    elif handler.command == "PUT" and token in ("mine-token", "new-token"):
        status, data = 200, b'{"state":"approved"}'
    elif handler.command == "PUT" and token == "blocked-token":
        status, data = 403, b'{"title":"blocked","code":"requestBlocked"}'
    elif handler.command == "PUT" and token == "old-form-token":
        status, data = 403, b'{"title":"old","code":"clientTokenRequired"}'
    elif handler.command == "PUT":
        status, data = 401, b'{"title":"unauthorized","code":"unauthorized"}'
    elif handler.path == "/v1/clients/request":
        status, data = 202, b'{"requestId":"r","state":"pending"}'
    else:
        status, data = 200, b'{"state":"approved","token":"new-token"}'
    handler.send_response(status)
    handler.send_header("Content-Type", "application/json")
    handler.send_header("Content-Length", str(len(data)))
    handler.end_headers()
    handler.wfile.write(data)


shared, shared_url, shared_seen = _stub(_shared)
shared_tokens = os.path.join(os.path.dirname(token_file), "shared-tokens.json")


def _shared_case(label, before, after, asks):
    with open(shared_tokens, "w", encoding="utf-8") as f:
        json.dump(before, f)
    del shared_seen[:]
    client = chmonos.Chmonos.connect(manifest, base_url=shared_url, token_file=shared_tokens, log=None)
    client._closed = True
    with open(shared_tokens, encoding="utf-8") as f:
        saved = json.load(f)
    asked = shared_seen.count(None) > 0
    check("控えの複数（{}）".format(label), saved.get(shared_url) == after and asked == asks and client.manifest_state == "approved")


_shared_case("別のソフトの物を飛ばし自分の物を使う・消さない", {shared_url: ["other-token", "mine-token"]}, ["other-token", "mine-token"], False)
_shared_case("前の形の1つが別のソフトの物なら求め直して足す", {shared_url: "other-token", "別の保存先": "x"}, ["other-token", "new-token"], True)
_shared_case("401 の物は捨て・別のソフトの物は残す", {shared_url: ["dead-token", "other-token", "mine-token"]}, ["other-token", "mine-token"], False)
_shared_case("古い形（403 clientTokenRequired）の物も捨てる", {shared_url: ["old-form-token", "mine-token"]}, ["mine-token"], False)
# 止められた（403 requestBlocked）トークンは有効なので捨てず、誤りとして上へ返す
with open(shared_tokens, "w", encoding="utf-8") as f:
    json.dump({shared_url: ["blocked-token", "mine-token"]}, f)
try:
    chmonos.Chmonos.connect(manifest, base_url=shared_url, token_file=shared_tokens, log=None)._closed = True
    blocked_error = None
except chmonos.ChmonosError as e:
    blocked_error = e
with open(shared_tokens, encoding="utf-8") as f:
    blocked_saved = json.load(f)
check("403 requestBlocked は捨てずに誤りで返す", blocked_error is not None and blocked_error.code == "requestBlocked" and blocked_saved.get(shared_url) == ["blocked-token", "mine-token"])
_shared_case("合わない値は無い物として求め直す", {shared_url: 12}, ["new-token"], True)
shared.shutdown()

# 結果を返す時に通信が切れても、一緒に受け取った残りの押しは、つなぎ直した後に1回ずつ処理する（C# の SdkCsharpClientTests と同じ場合）
drop = {"left": 1}


def _run(handler):
    status, data = 200, b"{}"
    if handler.path.startswith("/v1/plugin/events?"):
        after = int(handler.path.split("after=")[1].split("&")[0])
        events = [{"seq": n, "kind": "menu", "menu": {}} for n in (1, 2, 3) if n > after]
        data = json.dumps({"events": events, "last": 3, "epoch": "e", "reset": False, "dropped": 0}).encode()
    elif handler.path.endswith("/result") and drop["left"]:
        drop["left"] -= 1
        status = 503
    elif handler.path.endswith("/manifest"):
        data = b'{"state":"approved"}'
    handler.send_response(status)
    handler.send_header("Content-Type", "application/json")
    handler.send_header("Content-Length", str(len(data)))
    handler.end_headers()
    handler.wfile.write(data)


run_stub, run_url, _ = _stub(_run)
run_tokens = os.path.join(os.path.dirname(token_file), "run-tokens.json")
with open(run_tokens, "w", encoding="utf-8") as f:
    json.dump({run_url: ["run-token"]}, f)
run_client = chmonos.Chmonos.connect(manifest, base_url=run_url, token_file=run_tokens, log=None)
handled = []


def _on_menu(event):
    handled.append(event.seq)
    if len(handled) == 3:
        raise KeyboardInterrupt
    return "受けました"


run_client.run(_on_menu)
check("run：結果を返す通信が切れても残りの押しを失わない", handled == [1, 2, 3])
run_stub.shutdown()

failed = [name for name, ok in results if not ok]
print("{} 件中 {} 件が通った".format(len(results), len(results) - len(failed)))
sys.exit(1 if failed else 0)
