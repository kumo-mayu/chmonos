"""雛形1：Chmonos で選んでいる商品（無ければ開いている商品）の名前を出す。

動かし方： py show_selected.py      （chmonos.py を同じフォルダに置く）
初回は Chmonos に許可の窓が出るので［許可］を押す。「知らせる操作」（watch）の許可を使う。
"""
import sys

import chmonos

# 名前は Chmonos の窓に出る。python.exe から使うほかのスクリプトと重ねない
manifest = chmonos.Manifest("見本 選んだ商品（Python）", version="0.1.0", scopes=["watch"])


def main():
    try:
        client = chmonos.Chmonos.connect(manifest)
        current = client.get_current()
    except chmonos.ChmonosError as e:
        print(e)
        return 1

    ids = list((current.get("selection") or {}).get("itemIds") or [])
    target = (current.get("screen") or {}).get("target")
    if not ids and target and target.get("type") == "item":
        ids = [target["id"]]
    if not ids:
        print("Chmonos で商品が選ばれていません。検索で商品を選ぶか、商品ページを開いてください。")
        return 0

    for item_id in ids:
        item = client.get_item(item_id)
        print("{}（{}）".format(item["name"], item_id))
    return 0


if __name__ == "__main__":
    # 出力をファイルへ向けた時に、日本語の Windows の既定の文字コードで化けないようにする
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
