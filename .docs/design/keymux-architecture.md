---
title: "KeyMux の配列切り替えとメニューキー変換の仕様"
summary: "A案(レジストリで複数配列を有効化しトレイから切り替え)はIMEの入力言語一覧に項目が増えるため撤回。B案(RawInput+SendInputのデバイス別リマップ、レジストリ変更なし)を実装。メニューキー→半角/全角のLLフックは維持。"
created_at: "2026-12-15T08:21:45Z"
updated_at: "2026-12-15T11:40:00Z"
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
- そこで RawInput で「最後に打鍵したデバイス」を覚えておき、LL フックが飲み込むときにそのデバイスの割り当てを見る。文字キーや修飾キーは飲み込まないので、打鍵のたびにデバイスが更新される。
- `RIDEV_NOLEGACY` は使わない。付けると `SendInput` の注入までアプリに届かなくなる（実測）。
- US 割り当てのキーボードで、US と JIS で結果が違う記号キーだけを飲み込み、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。
- 注入には `dwExtraInfo = 0x4B4D0002` のマーカーを付け、フックが自分の注入を再処理しないようにする。
- シフトの押し直しは、実際に押されている側（左/右）を触る。
- 拡張スキャンコード（E0 付き）は変換対象にしない。Fn+W の矢印トグルはファームウェア側で完結するので素通し。
- 変換表は `UsJisMap`（`src/KeyMux.Core/UsJisMap.cs`）。JIS と結果が同じキーは `null` を返して素通しする。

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

### メニューキー → 半角/全角

- 配列プロファイルとは独立したトグル（`ProfileDocument.MenuKeyAsKanji`、既定 false）。トレイメニューの「メニューキーを半角/全角にする」で切り替え、`profiles.json` に保存して起動時に反映する。プロファイル切り替えでは状態を変えない。
- `WH_KEYBOARD_LL` フックで `vkCode == 0x5D`（VK_APPS）の down/up を飲み込む。
- down を飲み込んだときに `SendInput` で VK_KANJI（0x19）を注入する。
- 注入する `INPUT` の `dwExtraInfo` にマーカー `0x4B4D0001` を付け、フックが自分の注入を再処理しないようにする。
- メニューキー本来の機能は失われる（要件どおり）。
- IME 状態の観測は `ImmGetContext` にフォーカスされた子ウィンドウのハンドルを渡す。トップレベルハンドルでは `imc=NULL` になる。
- IME 非対応ウィンドウ（例: WinUI のメモ帳）では切り替わらない。

## 期待結果と確認方法

| 期待結果 | 確認方法 |
|---|---|
| US 割り当てのキーボードで `=` が `=` になる（`^` にならない） | 自己テスト `tests/KeyMux.Windows.Tests` の 4 項目 |
| US 割り当てのキーボードで `]` `[` `\` が US 配列どおりになる | 同上 |
| JIS 割り当てのキーボードは素通し | 手動確認（JIS キーボードで `^` `@` など） |
| メニューキーで IME が切り替わる | テキストボックスで IME の open 状態を確認 |
| 変換表が正しい | `tests/KeyMux.Tests` の `UsJisMap` テスト |
| デバイスキーの抽出が正しい | `tests/KeyMux.Tests` の `DeviceKey` テスト |

## 実装・検証との対応

- 実装済み（B案）: `DeviceKey` / `UsJisMap` / `DeviceAssignmentStore`（Core）、`RawInputSource` / `RawInputWindow` / `RemapEngine`（Windows）、`SettingsForm` / `TrayContext`（Tray）。
- 自動テスト: `tests/KeyMux.Tests` 64 件パス、`tests/KeyMux.Windows.Tests` 4 件パス（実機のフック経路）。
- 確認済み（プローブによる実測）:
  - 2 台同時接続でも配列は増えない（`docs/verification-2026-12-15.md` §1）。
  - RawInput は 2 台を別デバイスとして区別できる（同 §2、§3）。
  - US キーボードの記号は JIS 配列で解釈される（同 §4）。
  - LL フック + `SendInput` VK_KANJI で IME が切り替わる（同 §7）。
  - LL フックで飲み込むと `WM_INPUT` は届かない（同 §8）。
  - `RIDEV_NOLEGACY` は `SendInput` の注入も止める（同 §8）。
- 未確認: 実機での手動確認（US/JIS の実キーでの打鍵、トレイの設定画面操作）。

## 判断の根拠

- `docs/verification-2026-12-14.md`: 配列はデバイス単位で縛れない。プロセス内切り替えは可能。
- `docs/verification-2026-12-15.md`: 2 台同時接続の実測。RawInput でのデバイス判別、メニューキー変換の経路確認。
- 計画: `../archive/plan/20261215-0821-keymux-a-tray-switch-and-menu-key.md`
- 経緯: `../archive/history/20261215-0821-keymux-a-tray-switch-and-menu-key.md`
