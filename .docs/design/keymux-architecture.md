---
title: "KeyMux の配列切り替えとメニューキー変換の仕様"
summary: "A案(レジストリで複数配列を有効化しトレイから切り替え)はIMEの入力言語一覧に項目が増えるため撤回。B案(RawInput+SendInputのデバイス別リマップ、レジストリ変更なし)を実装。メニューキー→半角/全角のLLフック、メニューキー/Alt の修飾キー割り当て、スタートアップ登録を維持。"
created_at: "2026-12-15T08:21:45Z"
updated_at: "2026-12-16T03:05:00Z"
plan:
  - "../archive/plan/20261215-0821-keymux-a-tray-switch-and-menu-key.md"
walkthrough:
  - "../archive/walkthrough/20261216-0258-keymux-device-remap-and-modifiers.md"
---

# KeyMux の配列切り替えとメニューキー変換の仕様

## 目的と意図

1 台の PC に 1 つの配列、という前提を外す。US 配列と JIS 配列のキーボードを同時に挿している状態で、Windows の設定画面を開かずに配列を切り替えられるようにする。

Windows の配列はユーザー単位（`HKCU`）でフォアグラウンドのスレッドに適用され、物理キーボードとは結び付いていない（`docs/verification-2026-12-14.md`）。2 台同時接続でも配列は 1 本のままで両方に同じ配列が当たる（`docs/verification-2026-12-15.md`）。この制約の下で、まず「複数配列を同時に有効化し、トレイから切り替える」A案を採用する。

## 適用範囲

- 対象: KeyMux（Windows / .NET 10 / WinForms、外部 NuGet パッケージなし）。
- 前提: 書き込みは `HKCU` のみ。管理者権限と `HKLM` には触れない。
- **現行方針: B案（RawInput + SendInput のデバイス別リマップ、レジストリ変更なし）を実装済み。**
- 撤回: A案（レジストリで複数配列を有効化しトレイから切り替え）。IME の入力言語一覧に項目が増えるため（2026-12-15、history E005）。
- 維持: メニューキー → 半角/全角の LL フック（A案と独立に有効）。

## 採用した仕様（B案）

### デバイスの割り当て

- `%LOCALAPPDATA%\KeyMux\devices.json` に `[{ "deviceKey": "vid_352d&pid_2380", "layout": "us" }]` 形式で保存する。
- `deviceKey` は RawInput のデバイスパスから `vid_xxxx&pid_xxxx` を取り出したもの。同じキーボードの複数コレクション（`MI_00` / `MI_01&Col01` など）は同じキーにまとまる。
- `layout` は `jis`（素通し）/ `us`（記号を変換）/ `ignore`。
- 初回だけトレイメニューの「キーボードの割り当て...」で手動指定する。OS は US/JIS を自動判別できない（HID の国コードは両方 0x0C で、配列はユーザー単位のため）。
- レジストリは変更しない。

### 変換の仕組み

- **LL フックは飲み込めるがデバイスが分からない。RawInput はデバイスが分かるが、フックで飲み込んだ入力は届かない**（2026-12-15 実測）。
- **フックが呼ばれた時点では、同じキーの `WM_INPUT` はまだ届いていない**（keydown のフック時は 0 件、keyup のフック時には keydown の分が 1 件。`probe-hook-queue.ps1`）。「最後に打鍵したデバイス」で即断すると、キーボードを持ち替えた直後の 1 打鍵を必ず前の割り当てで判断する。
- そこで、US と JIS で結果が違う記号キーは **keydown を飲み込んで保留し、keyup を素通しして届く `WM_INPUT` でデバイスを確定してから注入する**。
- 保留は keydown の順に並べ、先頭から確定させる（打鍵の順序を崩さない）。一定時間（250ms）`WM_INPUT` が来なければ元のキーとして送り直す。
- `RIDEV_NOLEGACY` は使わない。付けると `SendInput` の注入までアプリに届かなくなる（実測）。
- US 割り当てのキーボードで、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。違えば元のキーを送り直す。
- 注入には `dwExtraInfo = 0x4B4D0002` のマーカーを付け、フックが自分の注入を再処理しないようにする。
- シフトの押し直しは、実際に押されている側（左/右）を触る。
- Ctrl / Alt / Win と同時押しのショートカットは触らない。
- 拡張スキャンコード（E0 付き）は変換対象にしない。Fn+W の矢印トグルはファームウェア側で完結するので素通し。
- 変換表は `UsJisMap`（`src/KeyMux.Core/UsJisMap.cs`）。JIS と結果が同じキーは通常素通しする。半角/全角と US バッククォート（scan 0x29）の判定待ちでは、後続の英数字・記号・空白・Backspace・Enter も同じキューに並べる。押下を送る前に届いた解放も保留し、送った後の解放は素通しする。

### メニューキー → 半角/全角

- 配列プロファイルとは独立したトグル（`ProfileDocument.MenuKeyAsKanji`、既定 false）。トレイメニューの「メニューキーを半角/全角にする」で切り替え、`profiles.json` に保存して起動時に反映する。
- `WH_KEYBOARD_LL` フックで `vkCode == 0x5D`（VK_APPS）の down/up を飲み込み、**離したとき**に `SendInput` で VK_KANJI（0x19）を注入する。
- メニューキーを押している間に他のキーが押されたら、その押下は「修飾キーとして使った」とみなし、半角/全角は出さない（コード表にないキーでも同じ）。
- 長押しのリピートでは状態を戻さない（`_menuDown` が既に true なら `_chordFired` を戻さない）。
- 注入する `INPUT` の `dwExtraInfo` にマーカー `0x4B4D0001` を付け、フックが自分の注入を再処理しないようにする。
- メニューキー本来の機能は失われる（要件どおり）。
- IME 状態の観測は `ImmGetContext` にフォーカスされた子ウィンドウのハンドルを渡す。トップレベルハンドルでは `imc=NULL` になる。
- IME 非対応ウィンドウ（例: WinUI のメモ帳）では切り替わらない。

### 修飾キー + 文字キーの割り当て

- `MenuChordMap`（`src/KeyMux.Core/MenuChordMap.cs`）: 修飾キー + 文字キー → 出力（VK / スキャン / 拡張キーか）。
  - Tab ミュート / Q ダウン / W アップ / E 戻る / R 再生・一時停止 / T 次 / J K L I 矢印。
- メニューキー: 押している間に対応キーが down したらコードを注入。コードのキーは keyup も飲み込む。
- Alt: **Alt は飲み込む**。素通しすると、注入した矢印に Alt が付いたまま（Alt+矢印）届き、IME の候補選択に使えないため。
  - 直前に打鍵したデバイス（`_lastDeviceKey`）が US 割り当てのときだけ修飾キーとして扱う（飲み込むと RawInput で Alt のデバイスが分からないため）。
  - コード表のキーは飲み込み、素の音量・再生・矢印を注入する（`_altSwallowed`、keyup も飲み込む）。
  - `MenuChordMap.TryGetForAlt` は Tab を除外。コード表にないキー（Tab など）は、そのときだけ Alt を注入して素通しする（Alt+Tab / Alt+F4 を残す）。
  - トレイメニューの「Alt を修飾キーにする」で切り替え（`ProfileDocument.AltAsModifier`、既定 false）。
  - Alt 押しっぱなし対策: 注入した Alt（`_altLive`）は、きっかけのキーを離した時点で必ず離し、`_altDown` も戻す。物理 Alt の up が Fn 層に飲まれて届かない経路（e元素で Alt+Fn）でも残らない。2 秒の見張り（`CheckAltState`）でも強制解放し、コードキーを押したときも残っていれば先に離す。Alt のキーリピートは飲み込むだけにして二重 down を防ぐ。
  - up の VK 一致では閉じない: 注入 Alt の解放は「up の VK がきっかけキーと一致」だと閉じそこねる。同じスキャンコードで VK だけが違うキー（半角/全角と US の ` など）の打ち間違いや別キーの押鍵を挟むと、見張りの 2 秒間 Alt が stuck して以降の打鍵（` など Shift 付きの注入）が chord 化して文字が出ない。VK の違う押鍵では一旦閉じてから注入し直し、up は VK に関わらず閉じる（物理 Alt 押下中の chord の別キー up は除く）。物理 Alt の up では残留した注入 Alt（`_altLiveKey`）も解放する。
- メディアと矢印は拡張キー（`KEYEVENTF_EXTENDEDKEY`）で送る。
- 制約: 一部のキーボード（e元素 CK611）はメニューキーが Fn2 を兼ねており、押下中は他のキーが PC に届かない。この場合メニューキーのコードは動かない（Alt で回避）。

### スタートアップ登録

- `StartupRegistration`（`src/KeyMux.Windows/StartupRegistration.cs`）: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` の `KeyMux` 値を読み書きする。管理者権限は要らない。
- 登録値は今の実行ファイルのパス（引用符付き）。
- トレイメニューの「PC 起動時に自動で立ち上げる」で登録/解除。開くたびに登録状態をチェックで表示する。

## 採用した仕様（A案・撤回済み）

> 以下は A案の仕様。2026-12-15 に撤回した。実装は残っているが、IME の一覧に項目が増えるため既定では使わない。



### レジストリ

| キー | 役割 |
|---|---|
| `HKCU\Keyboard Layout\Preload` | 有効にする配列の一覧。`1`, `2`, `3`… の連番値に配列 ID を並べる |
| `HKCU\Keyboard Layout\Substitutes` | 配列 ID の差し替え。`d0010411` のような別 ID を実体の配列に結び付ける |
| `HKCU\Keyboard Layout\Toggle` | 切り替えホットキーの設定 |

- `Preload` は既存の連番を保ったまま末尾に追加する。欠番を詰めない。
- `Substitutes` は同じ実体配列を別プロファイルとして登録するときに使う。
- 変更は差分のみ。全削除して書き直さない。ユーザーが手で入れた値は削除対象にしない。

### バックアップと復元

- 書き込み前に `Preload` / `Substitutes` / `Toggle` の現在値を `%LOCALAPPDATA%\KeyMux\backup-<timestamp>.json` に保存する。
- バックアップが読めない・書けない場合は起動エラーとして扱い、空の状態で上書きしない。
- 復元はバックアップとの差分のみ。

### 即時反映

- `Preload` はログオン時に読まれるため、書き換えだけでは今のセッションに反映されない。
- 書き込み後に `LoadKeyboardLayout` / `ActivateKeyboardLayout` で現在のスレッドに適用する。
- プロセス内での切り替えは軽い（`docs/verification-2026-12-14.md` §4）。他プロセスへの波及は実機で確認する。

## 期待結果と確認方法

| 期待結果 | 確認方法 |
|---|---|
| US 割り当てのキーボードで `=` が `=` になる（`^` にならない） | 自己テスト `tests/KeyMux.Windows.Tests` |
| US 割り当てのキーボードで `]` `[` `\` が US 配列どおりになる | 同上 |
| JIS 割り当てのキーボードは素通し | 手動確認（JIS キーボードで `^` `@` など） |
| JIS の半角/全角が `` ` `` にならない | 自己テスト（`JIS kanji key stays kanji`） |
| メニューキーの注入を再処理しない | 自己テスト（`menu-key injection is not remapped`） |
| メニューキーで IME が切り替わる（離したとき） | 手動確認 + 自己テスト（`menu alone inserts no text`） |
| メニュー + 文字キーで音量・再生・矢印が出る | 自己テスト（`menu+q lowers the volume`） |
| Alt + 文字キーで音量・再生・矢印が出る | 自己テスト（`alt+q lowers the volume`） |
| Alt+Tab は壊れない | 自己テスト（`alt+Tab is not remapped`） |
| スタートアップ登録の登録/解除/トグル | 自己テスト（`StartupRegistration`） |
| 変換表が正しい | `tests/KeyMux.Tests` の `UsJisMap` テスト |
| デバイスキーの抽出が正しい | `tests/KeyMux.Tests` の `DeviceKey` テスト |
| コード表が正しい | `tests/KeyMux.Tests` の `MenuChordMap` テスト |

## 実装・検証との対応

- 実装済み（B案）: `DeviceKey` / `UsJisMap` / `MenuChordMap` / `DeviceAssignmentStore`（Core）、`RawInputSource` / `RawInputWindow` / `RemapEngine` / `MenuKeyHook` / `StartupRegistration`（Windows）、`SettingsForm` / `TrayContext`（Tray）。
- 自動テスト: `tests/KeyMux.Tests` 92 件パス、`tests/KeyMux.Windows.Tests` 17 件パス（実機のフック経路）。
- 確認済み（プローブによる実測）:
  - 2 台同時接続でも配列は増えない（`docs/verification-2026-12-15.md` §1）。
  - RawInput は 2 台を別デバイスとして区別できる（同 §2、§3）。
  - US キーボードの記号は JIS 配列で解釈される（同 §4）。
  - LL フック + `SendInput` VK_KANJI で IME が切り替わる（同 §7）。
  - LL フックで飲み込むと `WM_INPUT` は届かない（同 §8）。
  - `RIDEV_NOLEGACY` は `SendInput` の注入も止める（同 §8）。
  - フック時点では同じキーの `WM_INPUT` はまだ届かない（`probe-hook-queue.ps1`）。
  - keydown だけ飲み込んでも keyup の `WM_INPUT` は届く（`probe-swallow-downonly.ps1`）。
  - Alt は素通しでも RawInput でデバイスが分かる（`probe-alt-modifier.ps1`）。
  - Alt を飲み込む方式では、Alt のデバイスは RawInput で見えないので直前に打鍵したデバイスで判定する。自己テストで alt+j が Alt なしで届くこと、alt+Tab が Alt 付き（WM_SYSKEYDOWN）で届くことを確認。
  - e元素 CK611 はメニューキー押下中に他のキーが届かない（Fn2）。
- 確認済み（実機の手動確認）: US キーボードの記号が US 配列どおりに入る。JIS キーボードは従来どおり。
  メニューキー単独の半角/全角が動く。ロジクールのメニューキー + Q で音量が下がる。
  2026-12-18: 識別・エイリアス・図面（US/JIS 切り替え・再起動後の保持）Pass。がちゃがちゃ入力（半角/全角と
  メニューキーの叩き分け）での Alt stuck は修正済み（`1925d52` 以降）。e元素の Fn+Esc で ` が出ない報告は
  Alt stuck による chord 化で、修正後に実機で解消を確認。

## 判断の根拠

- `docs/verification-2026-12-14.md`: 配列はデバイス単位で縛れない。プロセス内切り替えは可能。
- `docs/verification-2026-12-15.md`: 2 台同時接続の実測。RawInput でのデバイス判別、メニューキー変換の経路確認。
- 計画: `../archive/plan/20261215-0821-keymux-a-tray-switch-and-menu-key.md`
- 経緯: `../archive/history/20261215-0821-keymux-a-tray-switch-and-menu-key.md`
- 識別・エイリアスの計画/経緯/完了記録: `../archive/plan/20261216-0305-keyboard-identifier-and-alias.md`、`../archive/walkthrough/20261218-0900-keyboard-identifier-alias-and-alt-fix.md`
