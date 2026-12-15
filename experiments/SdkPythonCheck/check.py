"""chmonos.py の「よく使う物」の関数を一通り呼ぶ（Program.cs が立てた作り物の API に当てる）。

引数：API の URL（127.0.0.1）・トークンの控えのファイル（一時フォルダ）・chmonos.py のあるフォルダ。
動いている Chmonos を探さない（base_url を渡す）。トークンは渡された一時の控えにだけ書く
"""

import sys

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
client = chmonos.Chmonos.connect(manifest, base_url=base_url, token_file=token_file, log=None)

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
changes = client.get_changes()
check("get_changes", changes["sequence"] > 0)
check("get_changes（since・epoch）", client.get_changes(changes["sequence"], changes["epoch"])["reload"] is False)

client.close()
failed = [name for name, ok in results if not ok]
print("{} 件中 {} 件が通った".format(len(results), len(results) - len(failed)))
sys.exit(1 if failed else 0)
