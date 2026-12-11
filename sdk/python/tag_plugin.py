"""雛形2：商品の右クリックに「プラグイン ▸ 見本 タグ付け（Python） ▸ …」の項目を足し、押されたら動く。

  - 名前を表示：選んだ商品の名前をこの窓に出す
  - タグ「見本」を付ける：選んだ商品にユーザータグ「見本」を付ける（一覧に無ければ足す。許可 edit を使う）

動かし方： py tag_plugin.py      （chmonos.py を同じフォルダに置く。Ctrl+C で止める）
初回は Chmonos に許可の窓が出るので［許可］を押す。許すと、項目を押した時にこのスクリプトが動いていなければ
Chmonos が同じ python.exe でこのスクリプトを起動する。
"""
import os
import sys

import chmonos

manifest = chmonos.Manifest(
    "見本 タグ付け（Python）",
    version="0.1.0",
    scopes=["edit"],
    menu_items=[
        chmonos.Manifest.menu_item("show-names", "名前を表示", ["item", "selection"], needs=["name"]),
        chmonos.Manifest.menu_item("add-tag", "タグ「見本」を付ける", ["item", "selection"]),
    ],
    # Chmonos に起動してもらう時の引数。作業フォルダは python.exe のフォルダになるので、スクリプトは絶対パスで書く
    launch_args=[os.path.abspath(__file__)],
)


def on_menu(event):
    """押された項目ごとの処理。返した文が Chmonos の下の帯に出る。例外を投げると「失敗しました：…」と出る。"""
    if event.menu_id == "show-names":
        for item in event.items:
            print("名前：" + item["name"])
        return "{} 件の名前をツールの窓に出しました".format(len(event.items))
    if event.menu_id == "add-tag":
        for item in event.items:
            client.add_tag(item["itemId"], "見本", create_missing=True)
        return "{} 件にタグ「見本」を付けました".format(len(event.items))
    return "知らない項目です：" + str(event.menu_id)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    try:
        client = chmonos.Chmonos.connect(manifest)
    except chmonos.ChmonosError as e:
        print(e)
        sys.exit(1)
    print("つながりました：{}。商品を右クリックして「プラグイン」から選んでください。Ctrl+C で止めます。".format(client.store))
    client.run(on_menu)
