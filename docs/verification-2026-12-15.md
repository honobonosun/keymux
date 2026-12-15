# 実機検証 2026-12-15 — 2 台同時接続での実測

対象機: Windows / .NET 10.0.405
接続: JIS キーボード ロジクール `VID_046D&PID_C534` + US キーボード `VID_352D&PID_2380`(RYMICRO)

前回(2026-12-14)の「未検証」だった 2 台同時接続の実測。結論から:

**2 台は入力層(RawInput)で別デバイスとして区別できる。ただし Windows は両方に同じ配列(JIS)を適用する。**

## 確認した事実

### 1. 配列は 2 台挿しても増えない

2 台接続状態で `probe-layouts.ps1` を実行:

```
GetKeyboardLayoutList : 04110411 のみ
GetKeyboardLayout(0)  : 04110411
HKCU\Keyboard Layout\Preload : 1 = 00000411
HKCU\Keyboard Layout\Substitutes : (missing)
```

2 台目の US キーボードを挿しても、`Preload` も `GetKeyboardLayoutList` も増えない。
配列はユーザー単位のままで、デバイスとは結び付いていない(前回の結論を追認)。

### 2. RawInput は 2 台を別デバイスとして見る

`probe-rawinput.ps1` の出力(キーボードコレクション 4 本):

```
VID_352D&PID_2380&MI_01&Col02   (US キーボードの副コレクション)
VID_352D&PID_2380&MI_01&Col01   (US キーボードの副コレクション)
VID_352D&PID_2380&MI_00         (US キーボード本体)
VID_046D&PID_C534&MI_00         (JIS キーボード本体)
```

デバイスパスが別なので、`WM_INPUT` の `hDevice` から `GetRawInputDeviceInfo(RIDI_DEVICENAME)` で
どちらのキーボードから来たかを判別できる。

### 3. 打鍵ログで 2 台を分離できた

`probe-rawinput-keys.ps1` で 90 秒間の打鍵を記録。ユーザーは最初に US、後に JIS を打鍵。

| デバイス | DOWN 数 | 時間帯 |
|---|---|---|
| `VID_352D&PID_2380_MI00` (US) | 215 | 16:49:02.356 – 16:50:09.522 |
| `VID_046D&PID_C534_MI00` (JIS) | 78 | 16:49:20.013 – 16:49:30.259 |
| `VID_352D&PID_2380_MI01_Col01` (US 副) | 1 | 16:49:16.647 |

2 台は時間的に重なって(16:49:20–16:49:30)両方から入力があった。同時接続・同時入力は成立している。
副コレクション(MI_01)から 1 件だけ重複イベントが来たので、実装では MI_00 に絞るか
デバイスパスで重複排除が必要。

### 4. US キーボードの打鍵に JIS 配列が適用されている

US キーボード(352D)のスキャンコードと、Windows が返した VK の対応:

| スキャン | US 刻印 | 返った VK | JIS 配列での意味 |
|---|---|---|---|
| 0x0D | `=` | 0xDE (VK_OEM_7) | `^` |
| 0x1B | `]` | 0xDB (VK_OEM_4) | `[` |
| 0x27 | `;` | 0xBB (VK_OEM_PLUS) | `;` |
| 0x1A | `` ` `` | 0xC0 (VK_OEM_3) | `@` |
| 0x0C | `-` | 0xBD (VK_OEM_MINUS) | `-` |
| 0x2B | `\` | 0xDD (VK_OEM_5) | `\` |
| 0x33 | `,` | 0xBC (VK_OEM_COMMA) | `,` |
| 0x34 | `.` | 0xBE (VK_OEM_PERIOD) | `.` |
| 0x35 | `/` | 0xBF (VK_OEM_2) | `/` |

US の `=` が `^` に、`]` が `[` に、`` ` `` が `@` になっている。**JIS 配列が適用されている。**
ユーザーの実際の入力でも `=` → `＾`、`]` → `」`、`\` → `￥` が確認できた。

### 5. JIS 固有のスキャンコードは JIS キーボードからだけ来る

| スキャン | VK | 意味 | 出所 |
|---|---|---|---|
| 0x7D | 0xDC (VK_OEM_5) | `\` / `¥` | `VID_046D&PID_C534_MI00` のみ |
| 0x73 | 0xE2 (VK_OEM_102) | `ろ` | `VID_046D&PID_C534_MI00` のみ |

US キーボード(352D)からは 0x73 / 0x7D は 1 度も出なかった。
つまり JIS キーボードは JIS 固有キーを送ってくるので、配列を JIS のままにしておけば
JIS キーボード側はそのまま正しく動く。

## 設計への影響

前回の分岐(A: 全キーボード共通で切り替え / B: デバイスごとに固定)に対して、
今回の実測で **B の入力層での実現可能性が確認できた**。

- RawInput で `hDevice` → デバイスパスが取れる。2 台を区別できる。
- US キーボードのスキャンコードは JIS 配列で解釈されている。変換が必要なのは US 側の
  記号キー(`=`, `]`, `` ` ``, `;`, `-`, `\`, `,`, `.`, `/` など)。
- JIS キーボードは JIS 固有スキャン(0x73, 0x7D)を送るので、JIS 配列のままで正しい。

B を実装する場合の方式は RawInput + SendInput のリマップ層。
US キーボードからの入力を RawInput で判別し、JIS 配列で解釈された VK を
US 配列の VK に変換して送出する。または `SendInput` で `KEYEVENTF_SCANCODE` を使い
スキャンコードをそのまま流す方法もある(要検証)。

### 6. ハードウェア側のキー入れ替え(Fn+W)

US キーボード(E-element)は Fn+W で WASD を矢印キーにトグルする。これはキーボードの
ファームウェア側で完結しており、Windows には「矢印キーのスキャンコードが来た」としか
見えない。トグル状態はソフトから検知できない。

リマップ層を作る場合の制約:

- 拡張スキャンコード(E0 付き)は素通しにする。WASD が矢印に化けている間も壊さない。
- トグル状態を推測しない。来たスキャンコードをそのまま扱う。

### 7. メニューキー → 半角/全角 の変換経路

要件: メニューキー(US/JIS 両方にある)を半角/全角キーとして使う。

実測で確認したこと:

- メニューキーは `VK_APPS` (0x5D)、スキャン 0x5D、拡張フラグ付きで来る。
- US キーボードでは `MI_01&Col01` コレクションから来る(メインの `MI_00` ではない)。
- LL キーボードフックが RawInput より 1〜2ms 先に来る。相関可能。
- **LL フックで VK_APPS を飲み込み、`SendInput` で VK_KANJI (0x19) を注入すると IME が切り替わる。**
  合成 VK_APPS で自己テスト: `ime 0 → 1 → 0`、swallowed=2 / injected=2。

実装上の注意:

- 注入した入力には `dwExtraInfo` にマーカー(例 0x4B4D0001)を付け、フックが自分の注入を
  再処理しないようにする。
- フックは VK_APPS の down/up 両方を飲み込む。メニューキー本来の機能は失われる(要件どおり)。
- フォアグラウンドのウィンドウに IME コンテキストがある必要がある。IME 非対応の
  ウィンドウ(例: WinUI のメモ帳)では切り替わらない。
- IME 状態の観測は `ImmGetContext` に **フォーカスされた子ウィンドウのハンドル**を渡す。
  フォームのトップレベルハンドルでは `imc=NULL` になる。

## 未検証

- RawInput + SendInput リマップ層の実装コストと遅延。
- IME(日本語入力)との相互作用。US キーボードで日本語を打つ場合の挙動。
- `SendInput` で `KEYEVENTF_SCANCODE` を使った場合に、変換後の VK が正しく
  アプリに届くか。
- 副コレクション(MI_01)の重複イベントの扱い。

## 8. B案リマップ層の実測（2026-12-15 夜）

B案（RawInput + SendInput のデバイス別リマップ）の設計を決めるための実測。

### 8.1 LL フックで飲み込むと WM_INPUT は届かない

`probe-rawinput-swallow.ps1`（注入入力）と `probe-swallow-real.ps1`（実機のキー）で確認。

- フックが素通しのとき: `LL` の後に `RI`（WM_INPUT）が来る。
- フックが `0x0D` を飲み込んだとき: `LL` の後に `RI` が来ない。

→ 「フックで飲み込んでから RawInput でデバイスを見る」順序は使えない。
→ 逆に「RawInput で最後に打鍵したデバイスを覚えておき、フックの飲み込み時に見る」なら成立する。
   文字キーや修飾キーは飲み込まないので、打鍵のたびにデバイスが更新される。

### 8.2 RIDEV_NOLEGACY は注入まで止める

`probe-nolegacy-inject.ps1` で確認。

| 設定 | 注入した `a` がテキストボックスに入るか |
|---|---|
| `RIDEV_INPUTSINK` のみ | 入る（`[a]`） |
| `RIDEV_INPUTSINK \| RIDEV_NOLEGACY`（VK 注入） | 入らない（`[]`） |
| `RIDEV_INPUTSINK \| RIDEV_NOLEGACY`（スキャン注入） | 入らない（`[]`） |

→ `RIDEV_NOLEGACY` は使わない。レガシー入力を止めると `SendInput` の注入もアプリに届かない。

### 8.3 自己テスト（`tests/KeyMux.Windows.Tests`）で変換が通った

`RemapEngine` に US デバイスの打鍵を教え込み、JIS 配列のままの Windows 上で記号キーを注入:

```
focused=True fg=True
  ok   US '=' becomes '=' (not '^')
  ok   US ']' becomes ']' (not '[')
  ok   US '[' becomes '[' (not '@')
  ok   US '\' becomes '\'
remapped=4 last=vid_352d&pid_2380

passed=4 failed=0
```

- フックの生ログ（`probe-remap-log.ps1`）で、注入入力の `dwExtraInfo` が `0x4B4D0002` になっていること、フックが自分の注入を再処理していないことを確認。
- シフト押し直しは実際に押されている側（左/右）を触る。`GetAsyncKeyState` で判定。

### 8.4 実機のキーでの手動確認

US キーボードの記号（`=` `]` `[` `\` `;` など）は US 配列どおりに入った。JIS キーボードも従来どおり。

ただし **半角/全角キーだけが `` ` `` になる**不具合が出た。原因は 2 つ。

#### (1) フック時点では同じキーの WM_INPUT がまだ来ていない

`probe-hook-queue.ps1` で確認。

```
LL  w=256 vk=0x41 scan=0x1E extra=0x0
PEEK found=0
LL  w=257 vk=0x41 scan=0x1E extra=0x0
PEEK RI vk=0x41 scan=0x1E dev=(unknown)
PEEK found=1
```

- keydown のフック時点では、そのキーの `WM_INPUT` はまだ届いていない（`found=0`）。
- keyup のフック時点には、keydown の `WM_INPUT` が 1 件届いている。
- つまり「最後に打鍵したデバイス」で keydown を即断すると、**キーボードを持ち替えた直後の 1 打鍵を必ず前のキーボードの割り当てで判断する**。
- 半角/全角（`scan=0x29, vk=0x19`）は US の `` ` `` と同じスキャンで、Windows は JIS 配列のときも vk 0x19 を付ける（実測: JIS の半角/全角は `vk=0x19 scan=0x29`、US の `` ` `` も `vk=0x19 scan=0x29`）。区別できるのはデバイスだけ。
- これが「JIS の半角/全角が `` ` `` になる」の正体。JIS キーボードを触った直後でも、直前の打鍵が US だったため US の割り当てで変換されていた。

#### (2) メニューキーの注入を RemapEngine が再処理していた

- `MenuKeyHook` は `VK_KANJI`（`vk=0x19, scan=0x29`）を `dwExtraInfo = 0x4B4D0001` で注入する。
- `RemapEngine` は自分のマーカー `0x4B4D0002` しか見ていなかったので、この注入を「US の `` ` ``」と取り違え、`0x4B4D0002` で `@` 系に変換し直していた。
- 結果、US キーボードのメニューキーが半角/全角にならず `` ` `` が入る。

#### 直し方

- `RemapEngine` は `MenuKeyHook.InjectTag` も自分の注入として素通しする。
- 判定を keydown の即断から、**keydown を飲み込んで保留し、keyup を素通しして届く `WM_INPUT` でデバイスを確定してから注入する**形に変えた。
  - `probe-swallow-downonly.ps1` で、keydown だけ飲み込んでも keyup の `WM_INPUT` は届くことを確認（`RI vk=0xDE scan=0x0D flags=0x1 msg=0x101`）。
  - 保留は keydown の順に並べ、先頭から確定させる（打鍵の順序を崩さない）。
  - 一定時間（250ms）`WM_INPUT` が来ない保留は元のキーとして送り直す。
  - 文字が出るのはキーを離した時点になる。
- Ctrl / Alt / Win 同時押しは触らない（ショートカットを壊さない）。
- シフトは注入時点の状態を見て合わせる（キーを離した時点で押した時点と変わっていることがある）。

#### 自己テストの追加

`tests/KeyMux.Windows.Tests` に 2 件追加し、6/6 パス。

- `JIS kanji key stays kanji (not '`')` — JIS の半角/全角（`scan=0x29`）は元のキーのまま。
- `menu-key injection is not remapped to '`'` — タグ `0x4B4D0001` の注入は再処理しない。
