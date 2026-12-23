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
import hashlib
import json
import math
import os
import re
import socket
import time
import urllib.error
import urllib.parse
import urllib.request

__all__ = ["Chmonos", "ChmonosError", "Event", "Manifest", "Response", "SDK_VERSION", "list_running"]

# この SDK の版。Chmonos の版と同じ番号で、この版の Chmonos 以降で使える（/v1 の間は API の項目が増えるだけ。知らない欄は読み捨てる）。
# C# の ChmonosClient.SdkVersion と同じ値（SdkFunctionParityTests が照らす）
SDK_VERSION = "1.3.0"

# 長く待つ問い合わせ（plugin/events・request/result）は最長30秒なので、それより長く待つ
_HTTP_TIMEOUT = 60
# 許可の結果は 0〜30 秒まで待てる。道具の時間切れに当たらないよう少し短く
_APPROVAL_WAIT = 25
# つながらない時に探し直すまでの待ち（秒）。初めは3秒：Chmonos を起動し直すと、札とポートが出るまで数秒かかり、
# それより短く探しても空振りするだけ。倍ずつ延ばして上限30秒：項目は最後に取りに来てから60秒で灰色になるので
# （plugins.md）、起動し直した Chmonos で押せるようになるまでをその半分に収める。探すのは手元の札と 127.0.0.1 だけ
_RETRY_FIRST = 3
_RETRY_MAX = 30
# トークンの控えのフォルダ名を名前から作る時に _ へ置き換える字：Windows のファイル名に使えない字と「.」
# （「.」を残すと CON.tool の頭の CON が予約名に当たり、「.」「..」や末尾の「.」も Windows では別の意味になる）。
# C# の ChmonosClient.TokenFolderName と同じ字の並び（両言語のソフトが同じ名前なら同じフォルダを使う）
_INVALID_NAME_CHARS = re.compile(r'[<>:"/\\|?*.\x00-\x1f]')
# 一覧の1回の件数と、まとめて引く件数の上限（API の決まり：一覧は1回200件まで・items/batch も200件まで）
_PAGE_MAX = 200
# 確認の窓の結果を1回で待つ秒数。API は30秒まで待てるが、許しの結果と同じく道具の時間切れに当たらないよう少し短く
_CONFIRM_WAIT = 25
# Unity へ送った結果を読み直す間（秒）。送りの状態の道には待つ口が無いので手元で間を空ける。
# 取り込みは Unity の窓で人が選ぶので数秒〜数分かかり、1秒より細かく見ても早くならない。手元の 127.0.0.1 への GET なので軽い
_SEND_POLL = 1
# 確認の窓が done 以外で終わった時の code を、その場で行った時に返る HTTP の状態へ写す（local-api-organize.md「答えの形」）。
# 表に無い code（confirmationDenied・changedWhileConfirming）は 409
_CONFIRM_ERROR_STATUS = {"approvalUnavailable": 503, "storeBusy": 503, "scopeNotGranted": 403, "commandFailed": 500}
# 拡張の値を読む道（付け先の種類ごと。global は名前空間全体の値）
_EXTENSION_VALUE_PATHS = {
    "items": "/v1/items/{key}/extensions/{ns}",
    "modifications": "/v1/modifications/{key}/extensions/{ns}",
    "files": "/v1/files/{key}/extensions/{ns}",
    "shops": "/v1/shops/{key}/extensions/{ns}",
}


class ChmonosError(Exception):
    """Chmonos が断った時の誤り（problem+json）。code は変わらない機械向けの名前（scopeNotGranted など）。

    errors は、まとめて書く道（extensions の batch）が断った時の1件ずつの誤り（[{index, status, code, detail}]。無ければ None）
    """

    def __init__(self, status, code, message, part=None, errors=None):
        super().__init__(message)
        self.status = status
        self.code = code
        self.part = part
        self.errors = errors


def _path(template, *values):
    """道のひな形の {…} を、前から順に値で埋める（値は URL 用にエスケープする）。"""
    rest = iter(values)
    return re.sub(r"\{[^}]+\}", lambda _: urllib.parse.quote(str(next(rest)), safe=""), template)


def _with_query(path, **query):
    """値が None でない物だけを ?a=b で足す。"""
    pairs = [(k, "true" if v is True else "false" if v is False else v) for k, v in query.items() if v is not None]
    return path + ("?" + urllib.parse.urlencode(pairs) if pairs else "")


class Response:
    """send_raw の答え。status は HTTP の状態、headers はヘッダー（名前は小文字）、body は本文の JSON を読んだ物（無い・JSON でなければ None）。"""

    def __init__(self, status, headers, body, reason=None):
        self.status = status
        self.headers = headers
        self.body = body
        self._reason = reason

    def header(self, name):
        """ヘッダーの値（名前の大小文字は問わない。無ければ None）。"""
        return self.headers.get(name.lower())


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
        where = "保存先 {} の ".format(store) if store is not None else ""
        raise ChmonosError(0, "notRunning", "{}Chmonos が見つかりません。Chmonos を起動してください。".format(where))
    if len(found) > 1:
        roots = " / ".join(b.get("storeRoot", "") for b in found)
        raise ChmonosError(0, "manyRunning", "Chmonos が {} つ動いています。store= で保存先を選んでください：{}".format(len(found), roots))
    if found[0].get("port") is None:
        raise ChmonosError(0, "apiOff", "Chmonos の API がオフです。設定の「API」で「APIを使う」をオンにしてください。")
    return found[0]


def _locate(base_url, store, running_dir):
    """つなぐ先の URL と保存先。base_url が無ければ動いている Chmonos の札から探す。"""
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
    return base_url, store_key


# 通信の誤り：接続を断られた・切れた・時間切れ。OSError 全体にすると利用者の処理のファイルの誤りまで
# 「つながらない」と取り違えるので、通信の物だけにする
_NETWORK_ERRORS = (urllib.error.URLError, ConnectionError, socket.timeout)


def _unreachable(error):
    """待っても直る見込みのある誤りか：通信の誤り（Chmonos が閉じた・時間切れ）・起動の途中（札が無い・API がオフ・
    2つ動いている）・窓が閉じている／保存先を運んでいる（503）。"""
    if isinstance(error, ChmonosError):
        return error.status in (0, 503)
    return isinstance(error, _NETWORK_ERRORS)


def _token_folder_name(name):
    """トークンの控えのフォルダ名：使えない字を _ にした名前＋「-」＋元の名前（UTF-8）の SHA-256 の先頭8桁（16進の小文字）。
    置き換えだけだと a:b と a?b が同じフォルダになり、相手のトークンで manifest を送ると相手の登録を置き換えてしまう"""
    return "{}-{}".format(_INVALID_NAME_CHARS.sub("_", name), hashlib.sha256(name.encode("utf-8")).hexdigest()[:8])


def _too_old(error, tokenless_request=False):
    """許しの口が無い古い Chmonos なら、分かる誤りに替える。古い印は code の無い 404（道が無い）と、トークンなしの
    POST /v1/clients/request への 401（v1.2.0 は health・version・openapi.json の外をトークンなしで通さない。
    v1.3.0 からこの口はトークンなしで通るので 401 にならない）。code のある 404 は API の答えなのでそのまま"""
    if (error.status == 404 and error.code is None) or (tokenless_request and error.status == 401):
        return ChmonosError(error.status, "chmonosTooOld", "この Chmonos はソフトの許可の口がありません。Chmonos v{} 以降が要ります。Chmonos を新しくしてください。".format(SDK_VERSION))
    return error


def _check_path(path):
    """道は / で始まり、// や /\\ で始まらない物だけ。外の URL を渡されてもトークンを付けて外へ送らない
    （C# の HttpClient は絶対 URL・//host… を BaseAddress より優先する。両言語で同じに断る）。"""
    if not isinstance(path, str) or not path.startswith("/") or path[1:2] in ("/", "\\"):
        raise ValueError("道は / で始まる Chmonos の中の道だけです（例 /v1/items/1234567）。")


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    """転送に従わない。None を返すと、3xx はそのまま HTTPError になる。"""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class _CallbackFailure(Exception):
    """利用者の処理（on_other・on_reconnect）が投げた誤り。つなぎ直さずに、元の誤りのまま外へ出すために包む。"""

    def __init__(self, error):
        super().__init__(str(error))
        self.error = error


def _call(callback, *args):
    try:
        return callback(*args)
    except Exception as e:
        raise _CallbackFailure(e) from e


class Chmonos:
    """Chmonos のローカル API の口。connect() でつなぐ。"""

    def __init__(self, base_url, manifest, store_key, token_file, log, fixed_base_url=None, store=None, running_dir=None):
        self.base_url = base_url
        self.store = store_key
        self._manifest = manifest
        self._token_file = token_file
        self._log = log
        # つなぎ直す時に探し直す条件。保存先を指定せずに探してつないだ時も、最初につないだ保存先に固定する
        # （別の保存先の Chmonos へ黙って切り替えない。前に許していれば窓も出ずに別の保存先を書いてしまう）
        self._fixed_base_url = fixed_base_url
        self._store_wanted = store if store is not None or fixed_base_url is not None else store_key
        self._running_dir = running_dir
        # 探し直すまでの待ち方。試験で差し替えられるように持つ
        self._sleep = time.sleep
        self._token = None
        # 最後に manifest を送った（許しを得た）時の Chmonos の答えの state：approved・pending（増えた所を人が窓で見ている。
        # 許すまで前の内容のまま）・denied（変更は許されず前のまま）・approvalUnavailable。今の値は GET /v1/clients/me/manifest
        self.manifest_state = None
        # 直前の出来事の問い合わせの答え：溜まりすぎて捨てられた出来事の数（dropped）と、Chmonos が起動し直して
        # 通番を数え直していたか（reset。購読は Chmonos のメモリにしか無いので送り直す要がある）。poll_events を直に使う人向け
        self.last_dropped = 0
        self.last_reset = False
        self._after = 0
        self._epoch = ""
        self._closed = False
        # プロキシの設定（環境変数・Windows の設定）があってもトークンを外へ通さない。
        # 転送（3xx）にも従わない：既定の opener は転送先へも Authorization を付けたまま送る
        self._opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect())

    @classmethod
    def connect(cls, manifest, store=None, base_url=None, token_file=None, running_dir=None, log=print):
        """Chmonos を探してつなぐ。控えたトークンがあれば manifest を送り直し、無い・使えなければ許可を求める
        （Chmonos に窓が出て、人が［許可］を押すまで待つ）。

        store: Chmonos を2つ以上動かしている時に使う保存先のフォルダ。指定しなくても、つなぎ直しは最初につないだ保存先の Chmonos だけを待つ
        base_url: 探さずに直につなぐ先（試験用。127.0.0.1 だけ）
        token_file: トークンの控えの場所（既定は %LOCALAPPDATA%\\ChmonosPlugins\\{名前}-{名前の SHA-256 の先頭8桁}\\tokens.json。
            名前の使えない字と「.」は _ にする）
        log: 進み具合の知らせを受ける関数（トークンは決して渡さない）。黙らせるなら None
        """
        fixed = base_url
        base_url, store_key = _locate(fixed, store, running_dir)
        if token_file is None:
            token_file = os.path.join(os.environ.get("LOCALAPPDATA", ""), "ChmonosPlugins", _token_folder_name(manifest.name), "tokens.json")
        client = cls(base_url, manifest, store_key, token_file, log, fixed, store, running_dir)
        client._authorize()
        return client

    # ---- トークン ----

    def _say(self, message):
        if self._log:
            self._log(message)

    def _authorize(self):
        body = {"manifest": self._manifest.to_json()}
        # 控えのファイルは名前ごとなので、同じ名前の別のソフト（例えば同じ名前の Python と Unity の道具）のトークンも並ぶ。
        # 順に送り、別のソフトの物（409 otherProgram）は飛ばすだけで消さない（消すと相手が次に動いた時に同じ事が起き、互いに窓を出し合う）
        dead = []
        for token in self._read_tokens_here():
            self._token = token
            try:
                sent = self.put("/v1/clients/me/manifest", body)
            except ChmonosError as e:
                if e.status == 409 and e.code == "otherProgram":
                    continue
                # 取り消された（401）・古い形のトークン（403 clientTokenRequired）：控えから捨てて次を試す。
                # 有効なトークンにも 403 requestBlocked（止められた）が返るので、ほかの 403 は捨てずに上へ返す
                if not (e.status == 401 or (e.status == 403 and e.code == "clientTokenRequired")):
                    raise _too_old(e) from None
                dead.append(token)
                continue
            if dead:
                self._update_tokens(dead, None)
            self.manifest_state = (sent or {}).get("state")
            # pending：増えた所を Chmonos が人に聞いている（許すまでは前の内容のまま使える）
            if self.manifest_state == "pending":
                self._say("Chmonos の窓で、変わった所を確かめて［許可］を押してください（許すまでは前の内容のままです）。")
            elif self.manifest_state == "denied":
                self._say("manifest の変更は許可されませんでした（前の内容のまま使えます）。")
            return
        self._token = None
        if dead:
            # 許されなかった時も、使えないトークンを次に送り直さないよう先に捨てる
            self._update_tokens(dead, None)
            self._say("控えたトークンが使えません。もう一度許可を求めます。")

        self._say("Chmonos に許可を求めています。Chmonos の窓で［許可］を押してください。")
        try:
            ask = self.post("/v1/clients/request", body)
        except ChmonosError as e:
            # ここではトークンを付けていない（控えが無い・使えずに外した）
            raise _too_old(e, tokenless_request=True) from None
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
            # 初回の許しは manifest ごと許したので、送り直しの「聞かずに書いた」と同じ approved
            self.manifest_state = "approved"
            self._update_tokens([], self._token)
            return

    # トークンは保存先ごとに、自分のユーザーのフォルダ（%LOCALAPPDATA%）の下にだけ控える。
    # 控えないと、起動のたびに許可の窓が出る。画面・ログ・スクリプトのフォルダには出さない（共有や git に混ざる）。
    # 形は { 保存先: [トークン, …] }（同じ名前の別のソフトの分も並ぶ。sdk/csharp/ChmonosClient.cs と同じ形）
    def _read_tokens(self):
        try:
            with open(self._token_file, encoding="utf-8") as f:
                tokens = json.load(f)
            return tokens if isinstance(tokens, dict) else {}
        except (OSError, ValueError):
            return {}

    def _read_tokens_here(self):
        # 前の形（保存先ごとに1つの文字列）も読む。合わない値は無い物とする
        value = self._read_tokens().get(self.store)
        if isinstance(value, str):
            value = [value]
        return [t for t in value if isinstance(t, str) and t] if isinstance(value, list) else []

    def _update_tokens(self, remove, add):
        # 書く直前に読み直す（同じ名前の別のソフトが間に足したトークンを消さない）
        tokens = self._read_tokens()
        here = [t for t in self._read_tokens_here() if t not in remove and t != add]
        if add:
            here.append(add)
        tokens[self.store] = here
        os.makedirs(os.path.dirname(os.path.abspath(self._token_file)), exist_ok=True)
        # 同じフォルダの一時ファイルに書いてから置き換える（書きかけで落ちても、ほかの保存先のトークンを失わない）
        temp = "{}.{}.tmp".format(self._token_file, os.urandom(4).hex())
        try:
            with open(temp, "w", encoding="utf-8") as f:
                json.dump(tokens, f, ensure_ascii=False)
            os.replace(temp, self._token_file)
        finally:
            if os.path.exists(temp):
                os.remove(temp)

    # ---- 呼び出し ----

    def send_raw(self, method, path, body=None, headers=None, timeout=_HTTP_TIMEOUT):
        """1回の呼び出しを、状態とヘッダーごと返す（ETag・If-Match・If-None-Match を使う時に）。答えは Response。

        HTTP の状態では誤りにしない（304・412・404 なども status で返す。誤りにするのは request・get などの方）。
        headers は足すヘッダー（{"If-Match": etag} など）。Authorization は渡せない（トークンはクライアントが付ける。ValueError）。
        道の確かめ・トークン・転送に従わない事は request と同じ
        """
        _check_path(path)
        if headers and any(str(name).lower() == "authorization" for name in headers):
            raise ValueError("Authorization は渡せません（トークンはクライアントが付けます）。")
        data = None if body is None else json.dumps(body, ensure_ascii=False).encode("utf-8")
        request = urllib.request.Request(self.base_url + path, data=data, method=method)
        for name, value in (headers or {}).items():
            request.add_header(name, value)
        if data is not None:
            request.add_header("Content-Type", "application/json; charset=utf-8")
        if self._token:
            request.add_header("Authorization", "Bearer " + self._token)
        try:
            with self._opener.open(request, timeout=timeout) as response:
                status, reason, got, raw = response.status, response.reason, response.headers, response.read()
        except urllib.error.HTTPError as e:
            status, reason, got, raw = e.code, e.reason, e.headers, e.read()
        try:
            parsed = json.loads(raw.decode("utf-8")) if raw else None
        except ValueError:
            parsed = None
        return Response(status, {name.lower(): value for name, value in (got or {}).items()}, parsed, reason)

    def request(self, method, path, body=None, timeout=_HTTP_TIMEOUT):
        """1回の呼び出し。答えの JSON を読んで返す（本文が無ければ None）。2xx 以外は ChmonosError。

        誤りの文には Chmonos の title・detail・code だけを入れ、送った本文・トークンは入れない。
        path は / で始まる道だけ（http://… や //… は送らずに ValueError）。転送（3xx）には従わず ChmonosError
        """
        answer = self.send_raw(method, path, body, timeout=timeout)
        if 200 <= answer.status < 300:
            return answer.body
        problem = answer.body if isinstance(answer.body, dict) else {}
        message = problem.get("detail") or problem.get("title") or answer._reason
        raise ChmonosError(answer.status, problem.get("code"), "{} {}".format(answer.status, message), problem.get("part"), problem.get("errors"))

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

    # この区切りの関数は C# の ChmonosClient と1対1（名前は PascalCase＋Async）。docstring の「道：」は使う道で、
    # 試験（Chmonos.Api.Tests/SdkFunctionParityTests）が両言語のそろいと openapi にある事を照らす

    def get_item(self, item_id):
        """商品1件。名前は ["name"]。道：GET /v1/items/{id}"""
        return self.get(_path("/v1/items/{id}", item_id))

    def add_tag(self, item_id, top, sub=None, create_missing=False):
        """商品にユーザータグを1つ付ける（edit）。create_missing なら一覧に無い名前も一覧に足してから付ける。道：POST /v1/items/{id}/user-tags"""
        path = _path("/v1/items/{id}/user-tags", item_id)
        if create_missing:
            path += "?createMissing=true"
        return self.post(path, {"top": top, "sub": sub})

    def get_current(self):
        """今開いている画面と選んだ商品（watch）。選んだ商品の ID は ["selection"]["itemIds"]（選択が無い画面では selection が None）。道：GET /v1/plugin/current"""
        return self.get("/v1/plugin/current")

    def subscribe(self, *kinds):
        """画面の操作の知らせを受ける種類を選ぶ（itemOpened・selectionChanged・importFinished・screenChanged。watch）。道：PUT /v1/plugin/subscriptions"""
        return self.put("/v1/plugin/subscriptions", {"kinds": list(kinds)})

    # ---- ページ送り ----

    def fetch_all(self, path, body=None, max=None, key="items", page_size=_PAGE_MAX):
        """続きの印（cursor・nextCursor）を辿って、一覧の道の答えの key の欄を全部つないで返す。

        body が None なら GET（cursor・limit を問い合わせに足す）、あれば POST（体に足す）。max で件数の上限を切る。
        key は検索・/v1/items・/v1/recent が items、/v1/extensions/{ns}/items が ids
        """
        found = []
        cursor = None
        while max is None or len(found) < max:
            limit = page_size if max is None else min(page_size, max - len(found))
            if body is None:
                page = self.get(path + ("&" if "?" in path else "?") + urllib.parse.urlencode(
                    [("limit", limit)] + ([("cursor", cursor)] if cursor else [])))
            else:
                page = self.post(path, dict(body, cursor=cursor, limit=limit))
            found.extend(page.get(key) or [])
            previous, cursor = cursor, page.get("nextCursor")
            if not cursor:
                break
            # 同じ印が返り続けると終わらないので止める（本体の誤りか、道の取り違え）
            if cursor == previous:
                raise ChmonosError(0, "cursorRepeated", "続きの印が前と同じで、ページ送りが進みません（道：{}）。".format(path))
        return found if max is None else found[:max]

    def search_all(self, where=None, sort=None, max=None, options=None):
        """検索して当たった商品（要約）を全部返す。where は検索の式（{"text": "パーカー"} など）、sort は [{"field": "name", "order": "asc"}]。

        options は体に足す欄（{"includeHidden": False} など）。道：POST /v1/search
        """
        body = dict(options or {})
        if where is not None:
            body["where"] = where
        if sort is not None:
            body["sort"] = sort
        return self.fetch_all("/v1/search", body, max=max)

    def list_items(self, sort=None, max=None, has_unity_package=None):
        """商品の一覧（要約）を全部返す。sort は "wishCount:desc,name" の形。道：GET /v1/items"""
        return self.fetch_all(_with_query("/v1/items", sort=sort, hasUnityPackage=has_unity_package), max=max)

    # ---- 商品 ----

    def get_items(self, ids, include=None):
        """ID をまとめて詳細を引く。{"items": [...], "missing": [見つからない ID]}。200件を超えたら分けて送る。道：POST /v1/items/batch"""
        ids = list(ids)
        answer = {"items": [], "missing": []}
        for start in range(0, len(ids), _PAGE_MAX):
            body = {"ids": ids[start:start + _PAGE_MAX]}
            if include is not None:
                body["include"] = include
            page = self.post("/v1/items/batch", body)
            answer["items"].extend(page.get("items") or [])
            answer["missing"].extend(page.get("missing") or [])
        return answer

    def set_favorite(self, item_id, value=True):
        """お気に入りを付ける・外す（edit）。答えは書いた後の商品。道：PUT /v1/items/{id}/favorite"""
        return self.put(_path("/v1/items/{id}/favorite", item_id), {"value": value})

    def set_hidden(self, item_id, value=True):
        """非表示にする・戻す（edit）。道：PUT /v1/items/{id}/hidden"""
        return self.put(_path("/v1/items/{id}/hidden", item_id), {"value": value})

    def set_memo(self, item_id, memo):
        """メモを書く（None か空で消す。edit）。道：PUT /v1/items/{id}/memo"""
        return self.put(_path("/v1/items/{id}/memo", item_id), {"memo": memo})

    def remove_tag(self, item_id, top, sub=None):
        """ユーザータグを1つ外す（sub を省くと大分類ごと。edit）。道：POST /v1/items/{id}/user-tags/remove"""
        return self.post(_path("/v1/items/{id}/user-tags/remove", item_id), {"top": top, "sub": sub})

    def set_attributes(self, item_id, values, create_missing=False):
        """属性の値を書く（{"かわいさ": 80}。名指しした物だけ・None で外す。edit）。道：PATCH /v1/items/{id}/attributes"""
        path = _path("/v1/items/{id}/attributes", item_id)
        if create_missing:
            path += "?createMissing=true"
        return self.patch(path, {"values": values})

    def add_avatar(self, item_id, avatar_id):
        """対応アバターを1つ手で足す（avatar_id はアバターの商品 ID。edit）。道：POST /v1/items/{id}/avatars"""
        return self.post(_path("/v1/items/{id}/avatars", item_id), {"avatarId": avatar_id})

    def remove_avatar(self, item_id, avatar_id):
        """対応アバターを1つ消す（次の検出でも戻らない印を残す。edit）。道：POST /v1/items/{id}/avatars/remove"""
        return self.post(_path("/v1/items/{id}/avatars/remove", item_id), {"avatarId": avatar_id})

    def mark_used(self, item_id):
        """「使った」の足跡を打つ（edit。答えは None）。道：POST /v1/items/{id}/recent"""
        return self.post(_path("/v1/items/{id}/recent", item_id), {"kind": "used"})

    def get_description(self, item_id):
        """説明文（見出しごとの文と表示用の HTML）。道：GET /v1/items/{id}/description"""
        return self.get(_path("/v1/items/{id}/description", item_id))

    def show_item(self, item_id):
        """Chmonos の画面でこの商品のページを開く（open。答えは None）。道：POST /v1/items/{id}/show"""
        return self.post(_path("/v1/items/{id}/show", item_id))

    def reveal_item(self, item_id, path=None):
        """商品のファイルかフォルダをエクスプローラで開く（場所が1つなら path を省ける。open）。道：POST /v1/items/{id}/reveal"""
        return self.post(_path("/v1/items/{id}/reveal", item_id), {"path": path})

    # ---- Unity へ送る ----

    def send_to_unity(self, item_id, entry=None, zip_hash=None, project=None, allow_vpm_overlap=False, wait=False, timeout=None):
        """商品の unitypackage を開いている Unity へ送る（unity）。答えは送りの状態（sendId・state）。

        entry・zip_hash は unitypackage が1つなら、project は開いている Unity が1つなら省ける。
        wait=True なら終わるまで待って終わりの状態を返す（wait_send と同じ）。道：POST /v1/items/{id}/send-to-unity
        """
        body = {"entry": entry, "zipHash": zip_hash, "project": project, "allowVpmOverlap": allow_vpm_overlap}
        started = self.post(_path("/v1/items/{id}/send-to-unity", item_id), body)
        return self.wait_send(started["sendId"], timeout) if wait else started

    def wait_send(self, send_id, timeout=None):
        """送りが終わるまで待ち、終わりの状態を返す（state が imported・alreadyPresent・cancelled・stopped・editorClosed・failed）。

        送れなかった時も例外にせず状態で返す（problem に理由）。timeout 秒で待つのをやめた時は、その時の状態（sending など）を返す。
        道：GET /v1/unity/sends/{sendId}
        """
        deadline = None if timeout is None else time.monotonic() + timeout
        while True:
            status = self.get(_path("/v1/unity/sends/{sendId}", send_id))
            if status.get("state") not in ("queued", "sending"):
                return status
            if deadline is not None and time.monotonic() >= deadline:
                return status
            self._sleep(_SEND_POLL)

    def cancel_send(self, send_id):
        """送りを止める（unity）。止まれば state が stopped。Unity に残った取り込みの窓は閉じない。道：POST /v1/unity/sends/{sendId}/cancel"""
        return self.post(_path("/v1/unity/sends/{sendId}/cancel", send_id))

    # ---- 一覧 ----

    def list_user_tags(self):
        """ユーザータグの一覧と件数（リスト）。道：GET /v1/user-tags"""
        return self.get("/v1/user-tags")

    def list_attributes(self):
        """属性の一覧と評価した数（リスト）。道：GET /v1/attributes"""
        return self.get("/v1/attributes")

    def list_avatars(self):
        """アバターの登録簿（リスト）。道：GET /v1/avatars"""
        return self.get("/v1/avatars")

    def get_avatar(self, avatar_id):
        """登録簿のアバター1つ。道：GET /v1/avatars/{id}"""
        return self.get(_path("/v1/avatars/{id}", avatar_id))

    def list_shops(self):
        """ショップ（星・メモ・件数。リスト）。道：GET /v1/shops"""
        return self.get("/v1/shops")

    def get_shop(self, key):
        """ショップ1つ（key は一覧の key）。道：GET /v1/shops/{key}"""
        return self.get(_path("/v1/shops/{key}", key))

    def list_modifications(self, include_detached=False):
        """改変の一覧（リスト）。include_detached で外した使用アイテムも入れる。道：GET /v1/modifications"""
        return self.get(_with_query("/v1/modifications", include="detached" if include_detached else None))

    def get_modification(self, modification_id, include_detached=False):
        """改変1つ。道：GET /v1/modifications/{id}"""
        return self.get(_with_query(_path("/v1/modifications/{id}", modification_id), include="detached" if include_detached else None))

    # ---- 改変 ----

    def create_modification(self, avatar_id, name):
        """改変を作る（avatar_id は登録簿のアバター。同じアバターに同じ名前があれば 409。organize）。道：POST /v1/modifications"""
        return self.post("/v1/modifications", {"avatarId": avatar_id, "name": name})

    def add_modification_item(self, modification_id, item_id, variation_id=None, file_hash=None, package=None):
        """改変の使用アイテムに商品を足す（どのファイルを使ったかは分かる時だけ書く。organize）。道：POST /v1/modifications/{id}/members"""
        body = {"itemId": item_id, "variationId": variation_id, "fileHash": file_hash, "package": package}
        return self.post(_path("/v1/modifications/{id}/members", modification_id), body)

    def send_modification_to_unity(self, modification_id, project=None, choices=None, allow_vpm_overlap=False, wait=False, timeout=None):
        """改変の使用アイテムを順に Unity へ送る（unity）。choices は選ぶ必要がある行の [{"index", "zipHash", "entry"}]（GET …/send-plan で分かる）。

        wait=True なら終わるまで待つ（send_to_unity と同じ）。道：POST /v1/modifications/{id}/send-to-unity
        """
        body = {"project": project, "choices": choices, "allowVpmOverlap": allow_vpm_overlap}
        started = self.post(_path("/v1/modifications/{id}/send-to-unity", modification_id), body)
        return self.wait_send(started["sendId"], timeout) if wait else started

    def delete_modifications(self, ids, timeout=None):
        """改変を削除する（200件まで。organize）。Chmonos に確認の窓が出て、人が答えるまで待つ（wait_confirm と同じ）。

        道：POST /v1/modifications/delete
        """
        return self._confirmed(self.post("/v1/modifications/delete", {"ids": list(ids)}), timeout)

    # ---- 確認の窓 ----

    def wait_confirm(self, confirm_id, timeout=None):
        """確認の窓が要る書き込みの結果を待つ。done なら確かめの控え（{confirmId, state: "done", trusted, busy, …}）を返す。

        ［キャンセル］（confirmationDenied）・窓の間に対象が変わった（changedWhileConfirming）・窓が閉じている（approvalUnavailable）・
        失敗（commandFailed など）は ChmonosError（code は控えの code）。timeout 秒で待つのをやめた時は state が pending か running の控えを返す
        （送り直すと窓がもう1つ出るので、続けて待つか cancel_confirm でやめる）。道：GET /v1/confirms/{confirmId}
        """
        deadline = None if timeout is None else time.monotonic() + timeout
        while True:
            # 残りは切り上げる（切り捨てると1秒未満の残りで wait=0 になり、期限まで間を空けずに問い合わせ続ける）
            wait = _CONFIRM_WAIT if deadline is None else int(math.ceil(min(_CONFIRM_WAIT, max(0, deadline - time.monotonic()))))
            status = self.get(_path("/v1/confirms/{confirmId}", confirm_id) + "?wait={}".format(wait))
            state = status.get("state")
            if state == "done":
                return status
            if state not in ("pending", "running"):
                code = status.get("code") or state
                raise ChmonosError(_CONFIRM_ERROR_STATUS.get(code, 409), code, status.get("detail") or "行いませんでした（{}）。".format(state))
            if deadline is not None and time.monotonic() >= deadline:
                return status

    def cancel_confirm(self, confirm_id):
        """確認の窓を待つ書き込みをやめる（人が答える前だけ。許した後は 409 confirmEnded）。道：POST /v1/confirms/{confirmId}/cancel"""
        return self.post(_path("/v1/confirms/{confirmId}/cancel", confirm_id))

    def _confirmed(self, answer, timeout):
        """確認の窓が要る道の答えを、窓を待った後の控えの形にそろえる。信頼したソフトは API がその場で行う（答えは 204・{busy}）。"""
        if isinstance(answer, dict) and answer.get("confirmId"):
            return self.wait_confirm(answer["confirmId"], timeout)
        busy = answer.get("busy") if isinstance(answer, dict) else None
        return {"confirmId": None, "state": "done", "trusted": True, "busy": busy}

    # ---- 拡張の欄（自分のソフトの情報） ----

    def get_extension_values(self, namespace, target, key=None):
        """付け先1つの、名前空間 namespace の値（{namespace, target, key, values}）。

        target は items・modifications・files・shops・global（global は key を省く）。道：GET /v1/items/{key}/extensions/{ns}
        """
        if target == "global":
            return self.get(_path("/v1/extensions/{ns}/data", namespace))
        if target not in _EXTENSION_VALUE_PATHS:
            raise ValueError("target は items・modifications・files・shops・global のどれかです。")
        return self.get(_path(_EXTENSION_VALUE_PATHS[target], key, namespace))

    def write_extensions(self, namespace, entries):
        """値をまとめて書く（持ち主だけ・200件まで）。entries は [{"target", "key", "mode": "patch"|"put", "values"}]。

        1件でも誤りがあれば何も書かず ChmonosError（errors に1件ずつの誤り）。道：POST /v1/extensions/{ns}/batch
        """
        return self.post(_path("/v1/extensions/{ns}/batch", namespace), {"entries": list(entries)})

    def get_changes(self, since=0, epoch=None):
        """前に見た通番 since より後の変化（{epoch, sequence, reload, changes}）。次は答えの sequence と epoch を渡す。

        reload が True なら Chmonos が起動し直したので、読み直す。道：GET /v1/changes
        """
        return self.get(_with_query("/v1/changes", since=since, epoch=epoch))

    # ---- 知らせを受ける ----

    def poll_events(self, wait=30):
        """出来事を取る（最長 wait 秒待つ）。前に取った続きから返す。Chmonos が起動し直していたら manifest を送り直す。

        購読は呼んだ側が送り直す（run を使えば on_reconnect で知らせる）
        """
        events, reset = self._poll(wait)
        if reset:
            # 通番が数え直された。manifest を送り直す（同じ内容なら聞かれない）
            self._say("Chmonos が起動し直しました。つなぎ直します。")
            self._authorize()
        return events

    def _poll(self, wait):
        """出来事と、前に取った続きがある時に Chmonos が通番を数え直していたか（初めての問い合わせでは立てない）。"""
        query = urllib.parse.urlencode({"after": self._after, "wait": wait, "epoch": self._epoch})
        answer = self.get("/v1/plugin/events?" + query)
        reset = bool(answer.get("reset")) and bool(self._epoch)
        self.last_dropped = answer.get("dropped") or 0
        self.last_reset = reset
        self._after = answer.get("last", 0)
        self._epoch = answer.get("epoch") or ""
        return [Event(e, self._epoch) for e in answer.get("events") or []], reset

    def reply(self, event, ok, message):
        """押された項目の結果を返す。Chmonos の下の帯の文が message に替わる（100字まで）。"""
        return self.post("/v1/plugin/events/{}/result".format(event.seq), {"ok": ok, "message": message, "epoch": event.epoch})

    def run(self, on_menu, on_other=None, on_reconnect=None, on_dropped=None):
        """Ctrl+C で止めるまで出来事を待ち、項目が押されたら on_menu(event) を呼んで、返した文を結果として返す。

        on_menu が例外を投げたら「失敗しました」で返す。結果を Chmonos に断られた（400・404。時間が経った・起動し直したなど）時は、
        その1件だけ諦めて続ける。ほかの出来事は on_other へ（None なら捨てる）。
        Chmonos が閉じた（つながらない）・トークンが使えなくなった（401）・起動し直した（reset）時は、例外で終わらずに
        最初につないだ保存先の Chmonos を探し直し（別の保存先の Chmonos にはつながない）、manifest を送り直して（トークンが効かなければ許可を求め直して）から on_reconnect() を呼ぶ。
        購読は Chmonos のメモリにしか無いので、on_reconnect で送り直す。Ctrl+C ですぐ抜けて、bye を送る。
        許可されなかった・manifest の誤りなど、待っても直らない時は ChmonosError で終わる。
        溜まりすぎて捨てられた出来事があれば on_dropped(数) を呼ぶ（None なら知らせ（log）に1行）。
        on_other・on_reconnect・on_dropped が投げた誤りは、つなぎ直さずにそのまま外へ出す
        """
        # つなぎ直す理由。None の間はつながっている
        trouble = None
        wait_first = False
        # つなぎ直した直後の1回目の問い合わせ。ここで reset が来ても、つなぎ直しは済んでいるので重ねない
        fresh = False
        try:
            while True:
                try:
                    if trouble is not None:
                        self._recover(trouble, wait_first)
                        trouble = None
                        fresh = True
                        if on_reconnect:
                            _call(on_reconnect)
                    events, reset = self._poll(30)
                    if reset and not fresh:
                        # 新しい Chmonos の頭から取り直す（epoch は新しい物になっているので、次は reset にならない）
                        self._after = 0
                        trouble, wait_first = "Chmonos が起動し直しました。つなぎ直します。", False
                        continue
                    fresh = False
                    if self.last_dropped > 0:
                        if on_dropped:
                            _call(on_dropped, self.last_dropped)
                        else:
                            self._say("知らせを {} 件受け取れませんでした（溜まりすぎて Chmonos が古い方から捨てた）。今の状態は get_current・get_changes で取り直してください。".format(self.last_dropped))
                    # 手を付けた所までだけ通番を進める。まとめて進めると、途中の結果を返す通信が失敗してつなぎ直した時に、残りの押しが黙って消える。
                    # 手を付けた1件は、処理を二重に走らせないよう取り直さない
                    last = self._after
                    for event in events:
                        self._after = event.seq
                        if event.kind != "menu":
                            if on_other:
                                _call(on_other, event)
                            continue
                        self._handle_menu(event, on_menu)
                    self._after = last
                except _CallbackFailure as e:
                    # 利用者の処理の誤りは、つなぎ直さずに元の誤りのまま外へ出す
                    raise e.error from None
                except ChmonosError as e:
                    if e.status == 401:
                        # 取り消された。Chmonos は動いているので待たずに求め直す。つなぎ直した直後にまた断られたら、窓を出し続けないよう待つ
                        trouble, wait_first = "トークンが使えなくなりました。もう一度許可を求めます。", fresh
                    elif _unreachable(e):
                        trouble, wait_first = "Chmonos とつながりません（{}）。".format(e), True
                    else:
                        raise
                except _NETWORK_ERRORS as e:
                    trouble, wait_first = "Chmonos とつながりません（{}）。".format(e), True
        except KeyboardInterrupt:
            pass
        finally:
            # つながっていない時は bye を送らない（送り先が無い。Windows は閉じたポートへの接続が断られるまで2秒ほどかかり、止めるのが遅れる）
            if trouble is not None:
                self._closed = True
            self.close()

    def _handle_menu(self, event, on_menu):
        try:
            message, ok = on_menu(event) or "終わりました", True
        except Exception as e:  # ソフトの処理の誤りは Chmonos の帯に出して、待ち続ける
            message, ok = "失敗しました：{}".format(e), False
        try:
            self.reply(event, ok, message)
        except ChmonosError as e:
            if e.status not in (400, 404):
                raise
            self._say("結果を返せませんでした（{}）。この1件は諦めて続けます。".format(e))

    def _recover(self, reason, wait_first):
        """動いている Chmonos を探し直して manifest を送り直す（トークンが効かなければ許可を求め直す）。

        つながるまで待ちを延ばしながら繰り返し、待っても直らない誤りだけを投げる
        """
        self._say(reason)
        wait = _RETRY_FIRST
        attempt = not wait_first
        while True:
            if attempt:
                try:
                    # 札を読み直して、つなぐ先を今の Chmonos に合わせる（起動し直すとポートが変わる）
                    self.base_url, self.store = _locate(self._fixed_base_url, self._store_wanted, self._running_dir)
                    self._authorize()
                    self._say("つなぎ直しました：" + self.store)
                    return
                except (ChmonosError,) + _NETWORK_ERRORS as e:
                    if not _unreachable(e):
                        raise
                    if isinstance(e, ChmonosError) and e.code == "notRunning" and self._store_wanted is not None and self._fixed_base_url is None:
                        # 別の保存先の Chmonos だけが動いている時もここ（つなぎ直しは最初の保存先だけ）
                        self._say("{} の Chmonos を待っています。".format(self._store_wanted))
                    else:
                        self._say("まだつながりません（{}）。".format(e))
            self._say("{}秒後に探し直します。".format(wait))
            self._sleep(wait)
            wait = min(wait * 2, _RETRY_MAX)
            attempt = True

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
