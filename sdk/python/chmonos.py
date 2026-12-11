"""Chmonos のローカル API を使うソフト（プラグイン）用の1ファイルのクライアント。

このファイルを自分のスクリプトの隣へ写して ``import chmonos`` で使う（PyPI には出さない）。
標準ライブラリだけを使う（Windows の Python 3.8 以降）。使い方は sdk/README.md、呼び出しの詳しい形は GET /v1/openapi.json。

    import chmonos
    manifest = chmonos.Manifest("自分のソフトの名前", scopes=["edit"])
    client = chmonos.Chmonos.connect(manifest)      # 初回は Chmonos に許可の窓が出る
    print(client.get_item("1234567")["name"])
"""

import ctypes
import datetime
import json
import os
import re
import urllib.error
import urllib.parse
import urllib.request

__all__ = ["Chmonos", "ChmonosError", "Event", "Manifest", "list_running"]

# 長く待つ問い合わせ（plugin/events・request/result）は最長30秒なので、それより長く待つ
_HTTP_TIMEOUT = 60
# 許可の結果は 0〜30 秒まで待てる。道具の時間切れに当たらないよう少し短く
_APPROVAL_WAIT = 25
# Windows のファイル名に使えない文字（トークンの控えのフォルダ名を名前から作る時に置き換える）
_INVALID_NAME_CHARS = re.compile(r'[<>:"/\\|?*\x00-\x1f]')


class ChmonosError(Exception):
    """Chmonos が断った時の誤り（problem+json）。code は変わらない機械向けの名前（scopeNotGranted など）。"""

    def __init__(self, status, code, message, part=None):
        super().__init__(message)
        self.status = status
        self.code = code
        self.part = part


class Manifest:
    """自分のソフトの名乗り（docs/spec/plugin-manifest.md）。起動のたびに同じ物を送ってよい（同じなら Chmonos は聞かない）。

    name: Chmonos の許可の窓とメニューに出る名前（1〜64字）。python.exe から使うほかのスクリプトと名前を重ねない
    scopes: 求める許可。edit・organize・unity・open・watch。空なら読むだけ
    launch_args: 項目を押した時にソフトが動いていなければ、Chmonos に python.exe をこの引数で起動してもらう（None なら起動してもらわない）
    """

    def __init__(self, name, version=None, scopes=None, menu_items=None, namespace=None, launch_args=None):
        self.name = name
        self.version = version
        self.scopes = list(scopes or [])
        self.menu_items = list(menu_items or [])
        self.namespace = namespace
        self.launch_args = launch_args

    @staticmethod
    def menu_item(id, label, where, needs=None, ask=None):
        """メニューの項目を1つ作る。

        where: item・selection・file・unityPackage・modification・avatar・shop
        needs: 押された時に受け取る情報（item なら itemId・name・shop・category・files・unityPackages・avatars・tags）
        ask: 押した時に人に聞く物（docs/spec/plugin-menu-ask.md）
        """
        item = {"id": id, "label": label, "where": list(where)}
        if needs:
            item["needs"] = list(needs)
        if ask:
            item["ask"] = list(ask)
        return item

    def to_json(self):
        manifest = {"manifestVersion": 1, "name": self.name, "scopes": self.scopes}
        if self.version is not None:
            manifest["version"] = self.version
        if self.namespace is not None:
            manifest["namespace"] = self.namespace
        if self.menu_items:
            manifest["menu"] = {"items": self.menu_items}
        if self.launch_args is not None:
            manifest["launch"] = {"args": list(self.launch_args)}
        return manifest


class Event:
    """ソフトへの出来事1つ（GET /v1/plugin/events の events の1つ）。raw は JSON を読んだ辞書そのもの。"""

    def __init__(self, raw, epoch):
        self.raw = raw
        self.epoch = epoch
        self.seq = raw.get("seq")
        # menu（項目が押された）・itemOpened・selectionChanged・importFinished・screenChanged
        self.kind = raw.get("kind")
        self.menu = raw.get("menu") or {}
        # 押された項目の id・商品の並び（itemId と needs で頼んだ欄）・押した時に聞いた答え（ask の id → 値）
        self.menu_id = self.menu.get("id")
        self.items = self.menu.get("items") or []
        self.answers = self.menu.get("answers")


def _running_dir():
    return os.environ.get("CHMONOS_RUNNING_DIR") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Chmonos.Shared", "running")


def _parse_time(text):
    # 札の startedAt は小数の桁が7桁以下で揃わない（例 .12）。3.11 より前の fromisoformat は3桁か6桁しか読めないので6桁へ揃える
    text = text.replace("Z", "+00:00")
    match = re.match(r"^(.*?T\d{2}:\d{2}:\d{2})(?:\.(\d+))?(.*)$", text)
    if match:
        fraction = (match.group(2) or "")[:6].ljust(6, "0")
        text = match.group(1) + "." + fraction + match.group(3)
    return datetime.datetime.fromisoformat(text)


def _process_started_at(pid):
    """プロセスが始まった時刻（UTC）。無い・別のユーザーのプロセスなら None。"""
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.OpenProcess.restype = ctypes.c_void_p
    process_query_limited_information = 0x1000
    handle = kernel32.OpenProcess(process_query_limited_information, False, pid)
    if not handle:
        return None
    try:
        times = [ctypes.c_ulonglong() for _ in range(4)]
        if not kernel32.GetProcessTimes(ctypes.c_void_p(handle), *[ctypes.byref(t) for t in times]):
            return None
        # FILETIME は 1601-01-01 からの 100 ナノ秒
        return datetime.datetime(1601, 1, 1, tzinfo=datetime.timezone.utc) + datetime.timedelta(microseconds=times[0].value // 10)
    finally:
        kernel32.CloseHandle(ctypes.c_void_p(handle))


def list_running(running_dir=None):
    """動いている Chmonos の一覧（札のうち、プロセスが生きていて始まった時刻が合う物だけ。docs/spec/running-instances.md）。

    1つは {"processId", "storeRoot", "port"（API がオフなら None）, "version", …} の辞書
    """
    folder = running_dir or _running_dir()
    alive = []
    if not os.path.isdir(folder):
        return alive
    for name in os.listdir(folder):
        if not name.endswith(".json"):
            continue
        try:
            with open(os.path.join(folder, name), encoding="utf-8-sig") as f:
                badge = json.load(f)
            started = _process_started_at(int(badge["processId"]))
            # 番号は使い回されるので、プロセスの始まりが札と1秒以内の物だけ本人とみなす
            if started is None or abs((started - _parse_time(badge["startedAt"])).total_seconds()) > 1:
                continue
            alive.append(badge)
        except (OSError, ValueError, KeyError, TypeError):
            # 落ちて残った札・読めない札は飛ばす（消すのは Chmonos に任せる）
            continue
    return alive


def _find_running(store, running_dir):
    found = list_running(running_dir)
    if store is not None:
        found = [b for b in found if str(b.get("storeRoot", "")).lower() == store.lower()]
    if not found:
        raise ChmonosError(0, "notRunning", "Chmonos が見つかりません。Chmonos を起動してください。")
    if len(found) > 1:
        roots = " / ".join(b.get("storeRoot", "") for b in found)
        raise ChmonosError(0, "manyRunning", "Chmonos が {} つ動いています。store= で保存先を選んでください：{}".format(len(found), roots))
    if found[0].get("port") is None:
        raise ChmonosError(0, "apiOff", "Chmonos の API がオフです。設定の「API」で「APIを使う」をオンにしてください。")
    return found[0]


class Chmonos:
    """Chmonos のローカル API の口。connect() でつなぐ。"""

    def __init__(self, base_url, manifest, store_key, token_file, log):
        self.base_url = base_url
        self.store = store_key
        self._manifest = manifest
        self._token_file = token_file
        self._log = log
        self._token = None
        self._after = 0
        self._epoch = ""
        self._closed = False
        # プロキシの設定（環境変数・Windows の設定）があってもトークンを外へ通さない
        self._opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    @classmethod
    def connect(cls, manifest, store=None, base_url=None, token_file=None, running_dir=None, log=print):
        """Chmonos を探してつなぐ。控えたトークンがあれば manifest を送り直し、無い・使えなければ許可を求める
        （Chmonos に窓が出て、人が［許可］を押すまで待つ）。

        store: Chmonos を2つ以上動かしている時に使う保存先のフォルダ
        base_url: 探さずに直につなぐ先（試験用。127.0.0.1 だけ）
        token_file: トークンの控えの場所（既定は %LOCALAPPDATA%\\ChmonosPlugins\\{名前}\\tokens.json）
        log: 進み具合の知らせを受ける関数（トークンは決して渡さない）。黙らせるなら None
        """
        if base_url is None:
            badge = _find_running(store, running_dir)
            base_url = "http://127.0.0.1:{}".format(badge["port"])
            store_key = badge["storeRoot"]
        else:
            base_url = base_url.rstrip("/")
            store_key = store or base_url
        # 待つのは 127.0.0.1 だけ（docs/spec/local-api.md「守り」）。ほかへトークンを送らない
        host = urllib.parse.urlparse(base_url).hostname
        if not base_url.startswith("http://") or host not in ("127.0.0.1", "localhost"):
            raise ValueError("Chmonos の API は http://127.0.0.1:<ポート> だけです。")
        if token_file is None:
            safe = _INVALID_NAME_CHARS.sub("_", manifest.name)
            token_file = os.path.join(os.environ.get("LOCALAPPDATA", ""), "ChmonosPlugins", safe, "tokens.json")
        client = cls(base_url, manifest, store_key, token_file, log)
        client._authorize()
        return client

    # ---- トークン ----

    def _say(self, message):
        if self._log:
            self._log(message)

    def _authorize(self):
        body = {"manifest": self._manifest.to_json()}
        token = self._read_token()
        if token:
            self._token = token
            try:
                sent = self.put("/v1/clients/me/manifest", body)
                # pending：増えた所を Chmonos が人に聞いている（許すまでは前の内容のまま使える）
                if sent.get("state") == "pending":
                    self._say("Chmonos の窓で、変わった所を確かめて［許可］を押してください（許すまでは前の内容のままです）。")
                elif sent.get("state") == "denied":
                    self._say("manifest の変更は許可されませんでした（前の内容のまま使えます）。")
                return
            except ChmonosError as e:
                # 取り消された（401）・古い形のトークン（403 clientTokenRequired）：控えを捨てて求め直す
                if e.status not in (401, 403):
                    raise
                self._say("控えたトークンが使えません。もう一度許可を求めます。")
                self._token = None

        self._say("Chmonos に許可を求めています。Chmonos の窓で［許可］を押してください。")
        ask = self.post("/v1/clients/request", body)
        while True:
            # requestId は URL に入れず本文で送る（履歴とログに残さない）
            result = self.post("/v1/clients/request/result", {"requestId": ask["requestId"], "wait": _APPROVAL_WAIT})
            state = result.get("state")
            if state == "pending":
                continue
            if state != "approved":
                raise ChmonosError(403, state, "許可されませんでした（{}）。".format(state))
            if result.get("launch") == "unavailable":
                self._say("この Chmonos からは起動してもらえません。項目を使う時は、このスクリプトを自分で動かしてください。")
            self._token = result["token"]
            self._write_token(self._token)
            return

    # トークンは保存先ごとに、自分のユーザーのフォルダ（%LOCALAPPDATA%）の下にだけ控える。
    # 控えないと、起動のたびに許可の窓が出る。画面・ログ・スクリプトのフォルダには出さない（共有や git に混ざる）
    def _read_tokens(self):
        try:
            with open(self._token_file, encoding="utf-8") as f:
                tokens = json.load(f)
            return tokens if isinstance(tokens, dict) else {}
        except (OSError, ValueError):
            return {}

    def _read_token(self):
        return self._read_tokens().get(self.store)

    def _write_token(self, token):
        tokens = self._read_tokens()
        tokens[self.store] = token
        os.makedirs(os.path.dirname(self._token_file), exist_ok=True)
        with open(self._token_file, "w", encoding="utf-8") as f:
            json.dump(tokens, f, ensure_ascii=False)

    # ---- 呼び出し ----

    def request(self, method, path, body=None, timeout=_HTTP_TIMEOUT):
        """1回の呼び出し。答えの JSON を読んで返す（本文が無ければ None）。断られたら ChmonosError。

        誤りの文には Chmonos の title・detail・code だけを入れ、送った本文・トークンは入れない
        """
        data = None if body is None else json.dumps(body, ensure_ascii=False).encode("utf-8")
        request = urllib.request.Request(self.base_url + path, data=data, method=method)
        if data is not None:
            request.add_header("Content-Type", "application/json; charset=utf-8")
        if self._token:
            request.add_header("Authorization", "Bearer " + self._token)
        try:
            with self._opener.open(request, timeout=timeout) as response:
                text = response.read().decode("utf-8")
        except urllib.error.HTTPError as e:
            try:
                problem = json.loads(e.read().decode("utf-8"))
            except ValueError:
                problem = {}
            if not isinstance(problem, dict):
                problem = {}
            message = problem.get("detail") or problem.get("title") or e.reason
            raise ChmonosError(e.code, problem.get("code"), "{} {}".format(e.code, message), problem.get("part")) from None
        return json.loads(text) if text else None

    def get(self, path):
        return self.request("GET", path)

    def post(self, path, body=None):
        return self.request("POST", path, body)

    def put(self, path, body):
        return self.request("PUT", path, body)

    def patch(self, path, body):
        return self.request("PATCH", path, body)

    def delete(self, path):
        return self.request("DELETE", path)

    # ---- よく使う物 ----

    def get_item(self, item_id):
        """商品1件（GET /v1/items/{id}）。名前は ["name"]。"""
        return self.get("/v1/items/" + urllib.parse.quote(item_id, safe=""))

    def add_tag(self, item_id, top, sub=None, create_missing=False):
        """商品にユーザータグを1つ付ける（許可 edit が要る）。create_missing なら一覧に無い名前も一覧に足してから付ける。"""
        path = "/v1/items/" + urllib.parse.quote(item_id, safe="") + "/user-tags"
        if create_missing:
            path += "?createMissing=true"
        return self.post(path, {"top": top, "sub": sub})

    def get_current(self):
        """今開いている画面と選んだ商品（許可 watch が要る）。選んだ商品の ID は ["selection"]["itemIds"]（選択が無い画面では selection が None）。"""
        return self.get("/v1/plugin/current")

    def subscribe(self, *kinds):
        """画面の操作の知らせを受ける種類を選ぶ（itemOpened・selectionChanged・importFinished・screenChanged。許可 watch が要る）。"""
        return self.put("/v1/plugin/subscriptions", {"kinds": list(kinds)})

    # ---- 知らせを受ける ----

    def poll_events(self, wait=30):
        """出来事を取る（最長 wait 秒待つ）。前に取った続きから返す。Chmonos が起動し直していたら manifest を送り直す。"""
        query = urllib.parse.urlencode({"after": self._after, "wait": wait, "epoch": self._epoch})
        answer = self.get("/v1/plugin/events?" + query)
        if answer.get("reset") and self._epoch:
            # 通番が数え直された。manifest を送り直す（同じ内容なら聞かれない）。購読は呼んだ側が送り直す
            self._say("Chmonos が起動し直しました。つなぎ直します。")
            self._authorize()
        self._after = answer.get("last", 0)
        self._epoch = answer.get("epoch") or ""
        return [Event(e, self._epoch) for e in answer.get("events") or []]

    def reply(self, event, ok, message):
        """押された項目の結果を返す。Chmonos の下の帯の文が message に替わる（100字まで）。"""
        return self.post("/v1/plugin/events/{}/result".format(event.seq), {"ok": ok, "message": message, "epoch": event.epoch})

    def run(self, on_menu, on_other=None):
        """Ctrl+C で止めるまで出来事を待ち、項目が押されたら on_menu(event) を呼んで、返した文を結果として返す。

        on_menu が例外を投げたら「失敗しました」で返す。ほかの出来事は on_other へ（None なら捨てる）。終わる時に bye を送る
        """
        try:
            while True:
                for event in self.poll_events(30):
                    if event.kind != "menu":
                        if on_other:
                            on_other(event)
                        continue
                    try:
                        message, ok = on_menu(event) or "終わりました", True
                    except Exception as e:  # ソフトの処理の誤りは Chmonos の帯に出して、待ち続ける
                        message, ok = "失敗しました：{}".format(e), False
                    self.reply(event, ok, message)
        except KeyboardInterrupt:
            pass
        finally:
            self.close()

    def close(self):
        """終わる事を Chmonos に知らせる（POST /v1/plugin/bye）。知らせないと、最後に取りに来てから60秒は動いている扱いで、
        その間に押された項目は起動されずに積まれる。送れなくても構わない
        """
        if self._closed:
            return
        self._closed = True
        try:
            self.request("POST", "/v1/plugin/bye", timeout=3)
        except (ChmonosError, OSError):
            pass
