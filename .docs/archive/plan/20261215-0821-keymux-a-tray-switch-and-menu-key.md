---
title: "KeyMux: 配列切り替えとメニューキー→半角/全角の実装"
summary: "A案(レジストリで複数配列を有効化しトレイから切り替え)はIMEの入力言語一覧に項目が増えるUX問題で撤回。B案(RawInput+SendInputのデバイス別リマップ、レジストリ変更なし)を実装。メニューキー/Alt の修飾キー割り当て、スタートアップ登録、README/MIT ライセンスまで完了。"
created_at: "2026-12-15T08:21:45Z"
updated_at: "2026-12-16T02:58:00Z"
progress: "18/18"
history:
  - "../history/20261215-0821-keymux-a-tray-switch-and-menu-key.md"
design:
  - "../../design/keymux-architecture.md"
walkthrough:
  - "../walkthrough/20261216-0258-keymux-device-remap-and-modifiers.md"
---

# KeyMux A案: トレイ配列切り替えとメニューキー→半角/全角の実装

## Goal（ゴール）

1. トレイアイコンから JIS / US の配列プロファイルを選ぶと、全キーボード共通の配列が即座に切り替わる。
2. 切り替え時に `HKCU\Keyboard Layout\Preload` / `Substitutes` が更新され、再ログインなしで反映される。
3. 「元の設定に戻す」で、KeyMux が最初に触る前のレジストリ状態へ戻せる。
4. メニューキー（US/JIS どちらのキーボードでも）を押すと、半角/全角キーとして IME が切り替わる。
5. 上記が `dotnet build` と自動テストで検証でき、実機での手動確認結果が記録されている。
6. メニューキー→半角/全角は配列プロファイルとは独立したトグルで切り替えられ、プロファイル切り替えで状態が変わらない。
7. B案: US 割り当てのキーボードの記号キーが、JIS 配列のままの Windows 上で US 配列どおりの文字になる（`=` が `^` にならない）。
8. B案: US/JIS の割り当ては設定画面から手動で指定でき、`devices.json` に保存される。レジストリは変更しない。

## Why（意図）

- Windows は配列をユーザー単位（`HKCU`）でしか持たず、物理キーボードごとに割り当てる仕組みが無い（`docs/verification-2026-12-14.md`）。
- 2026-12-15 の実測で、2 台同時接続でも配列は 1 本のままで両方に JIS が当たることが確認された（`docs/verification-2026-12-15.md`）。
- したがって現実的な第一歩は「複数配列を同時に有効化し、トレイから切り替える」A案。レジストリだけで完結し、実装が小さく危険も少ない。
- メニューキー→半角/全角は、US キーボードに半角/全角キーが無いことへの実用的な補完。2026-12-15 の実測で LL フック + `SendInput` VK_KANJI の経路が通ることを確認済み（同 §7）。
- B案（RawInput + SendInput のデバイス別リマップ層）は IME との相性が最大のリスクで、A案の価値を先に確認してから着手する。

## What（対象と範囲）

### 追加するもの

```
keymux/
  KeyMux.slnx
  src/
    KeyMux.Core/
      KeyboardLayoutProfile.cs     プロファイル定義（Id, DisplayName, LayoutId, SubstituteId, Hotkey）
      ProfileStore.cs              JSON 永続化（%LOCALAPPDATA%\KeyMux\profiles.json）
      RegistryState.cs             Preload / Substitutes / Toggle のスナップショットモデル
      LayoutDiff.cs                現状 → 目標 の差分計算（純粋関数）
      Validation.cs                プロファイル検証
    KeyMux.Windows/
      LayoutRegistry.cs            HKCU\Keyboard Layout の読み書き
      BackupStore.cs               書き込み前バックアップと復元
      LayoutActivator.cs           LoadKeyboardLayout / ActivateKeyboardLayout
      MenuKeyHook.cs               LL キーボードフック（VK_APPS → VK_KANJI）
    KeyMux.Tray/
      Program.cs                   WinForms トレイ常駐
      TrayMenu.cs                  プロファイル一覧・チェック・復元
  tests/
    KeyMux.Tests/
      Program.cs                   コンソール式アサーションランナー
      *.cs                         テストケース
  scripts/
    probes/                        検証用プローブ（整理して移動）
    Publish.ps1
```

### 整理するもの

- `scripts/probe-*.ps1` を `scripts/probes/` へ移動する。
- 実測で結論が出たもの（layouts, rawinput, rawinput-keys, hook-order, menu-selftest, ime-typing3）は残す。
- 観測ミスで終わった探索版（ime-toggle, ime-toggle2, ime-toggle3, ime-typing, ime-typing2, ime-attach, ime-crossproc, menu-to-kanji）は削除する。結論は `docs/verification-2026-12-15.md` に残っている。

### 追加するもの（B案）

```
src/KeyMux.Core/
  DeviceLayout.cs              DeviceLayout 列挙（Jis / Us / Ignore）
  DeviceKey.cs                 デバイスパス → "vid_xxxx&pid_xxxx" の抽出
  UsJisMap.cs                  US スキャン → JIS 配列での (VK, スキャン, シフト) 変換表
  DeviceAssignmentStore.cs     devices.json の読み書き
src/KeyMux.Windows/
  RawInput.cs                  RawInput の登録・デバイス列挙・WM_INPUT の解釈
  RawInputWindow.cs            WM_INPUT を受け取る不可視ウィンドウ
  RemapEngine.cs               LL フック + 最後のデバイス判定 + SendInput 注入
src/KeyMux.Tray/
  SettingsForm.cs              キーボードの割り当て画面（JIS / US / 無視）
tests/
  KeyMux.Windows.Tests/        実機のフック経路の自己テスト
```

### スコープ外

- 管理者権限・`HKLM` の変更。
- ホットキーによる切り替え（プロファイルに項目は持つが、トレイメニューからの切り替えを先に完成させる）。
- IME 非対応ウィンドウでの半角/全角切り替え。
- OS による US/JIS の自動判別（HID の国コードは両方 0x0C で、配列はユーザー単位のため不可能。初回は手動指定）。
- 拡張スキャンコード（E0 付き）の変換。Fn+W の矢印トグルは素通し。

## How（実装方針）

### 1. レジストリ差分は「差分のみ」

`LayoutDiff` は現在の `Preload` / `Substitutes` と目標プロファイル群から、値の追加・更新・削除のリストを返す純粋関数にする。全削除して書き直すことはしない。ユーザーが手で入れた値（KeyMux が作ったものと区別できない値）は削除対象にしない。

- `Preload` は `1`, `2`, `3`… の連番。欠番を詰めるのではなく、既存の連番を保ったまま末尾に追加する。
- `Substitutes` は `d0010411` のような別 ID → 実体配列の対応。同じ実体配列を別プロファイルとして登録するときに使う。

### 2. バックアップは書き込みの前提条件

`%LOCALAPPDATA%\KeyMux\backup-<timestamp>.json` に `Preload` / `Substitutes` / `Toggle` の現在値を書く。書けない・読めない場合は起動エラーとして扱い、空の状態で上書きしない。復元はバックアップとの差分のみ。

### 3. 即時反映

`Preload` はログオン時に読まれるため、書き換えだけでは今のセッションに反映されない。`LoadKeyboardLayout` / `ActivateKeyboardLayout` で現在のスレッドに適用する。2026-12-14 の実測で、プロセス内での切り替えは軽いことを確認済み（`docs/verification-2026-12-14.md` §4）。他プロセスへの波及は実機で確認する。

### 4. メニューキー→半角/全角

- `WH_KEYBOARD_LL` フックで `vkCode == 0x5D`（VK_APPS）の down/up を飲み込む。
- down を飲み込んだときに `SendInput` で VK_KANJI（0x19）を注入する。
- 注入する `INPUT` の `dwExtraInfo` にマーカー（`0x4B4D0001`）を付け、フックが自分の注入を再処理しないようにする。
- IME 状態の観測は `ImmGetContext` にフォーカスされた子ウィンドウのハンドルを渡す（トップレベルでは `imc=NULL`）。
- フックは常駐プロセスのメッセージループ上で動かす。トレイの WinForms メッセージループに相乗りする。

### 5. テストの仕組みを先に作る

外部 NuGet パッケージなしの制約があるため、`tests/KeyMux.Tests` はコンソールアプリのアサーションランナーにする。失敗時に非ゼロ終了。`dotnet run --project tests/KeyMux.Tests -c Release` で実行できる形にする。

### 方針変更（2026-12-15）: A案の撤回と B案の再検討

A案を実装して実機確認したところ、**IME の入力言語一覧に項目が増える**問題が判明した。

- `Preload` に `00000409` を足すと「English (US)」が増える。
- `Substitutes` で `00000411` → `00000409` に差し替え、`LoadKeyboardLayout("00000411", KLF_ACTIVATE | KLF_SUBSTITUTE_OK)` で得られる HKL `0x04090411` は「日本語US」として一覧に現れる。
- どの経路でも一覧に項目が増え、「IME は常に使用する」「一覧を増やさない」という要件を満たせない。ユーザー判断で A案を撤回した。

→ **B案（RawInput + SendInput のデバイス別リマップ、レジストリ変更なし）を再検討する。** 設計案は下記のまま。メニューキー→半角/全角の LL フックは A案と独立に有効なので維持する。

### 設計（B案・実装済み）

**B案: 物理キーボードごとに配列を固定する（レジストリ変更なし）**

- RawInput で `hDevice` → デバイスパスを取り、`vid_xxxx&pid_xxxx` の機種キーで US キーボードを判別する。
- **LL フックは飲み込めるがデバイスが分からない。RawInput はデバイスが分かるが、フックで飲み込んだ入力は届かない**（2026-12-15 実測、`docs/verification-2026-12-15.md` §8.1）。
- そこで RawInput で「最後に打鍵したデバイス」を覚えておき、LL フックが飲み込むときにそのデバイスの割り当てを見る。
- US 割り当てのキーボードで、US と JIS で結果が違う記号キーだけを飲み込み、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。
- 注入には `dwExtraInfo = 0x4B4D0002` のマーカーを付け、フックが自分の注入を再処理しないようにする。
- `RIDEV_NOLEGACY` は使わない。付けると `SendInput` の注入までアプリに届かなくなる（同 §8.2）。
- シフトの押し直しは実際に押されている側（左/右）を触る。
- 拡張スキャンコード（E0 付き）は変換対象にしない。Fn+W の矢印トグルはファームウェア側で完結するので素通し。
- 割り当ては `%LOCALAPPDATA%\KeyMux\devices.json` に保存し、トレイメニューの「キーボードの割り当て...」から手動で指定する。
- 難所だった IME との相互作用は、記号キーだけを変換し、文字キー・変換キーは素通しすることで回避する。

## Test Plan（検証計画）

### 自動テスト

```powershell
dotnet build KeyMux.slnx -c Release
dotnet run --project tests/KeyMux.Tests -c Release
```

テストケース（ポジティブとネガティブの両方）:

- `ProfileStore`: 保存 → 読み込みの往復で内容が一致する。壊れた JSON は例外になる。
- `Validation`: 空の LayoutId、重複する Id、不正な形式の LayoutId を拒否する。
- `LayoutDiff`: 空の Preload に 2 プロファイルを追加する。既存の連番を保つ。ユーザー手動の値を削除しない。Substitutes の差し替えを生成する。変更が無いときは空の差分を返す。
- `BackupStore`: 書き込み先が作れないときに例外を投げ、レジストリに触らない。

### 手動確認（実機）

1. KeyMux.Tray を起動し、トレイアイコンが出ることを確認する。
2. プロファイル一覧から US を選び、`GetKeyboardLayoutList` と `HKCU\Keyboard Layout\Preload` が変わることを確認する。
3. JIS に戻し、元の状態に戻ることを確認する。
4. 「元の設定に戻す」でバックアップどおりの状態になることを確認する。
5. メニューキーを押し、IME が切り替わることを確認する（US/JIS 両方のキーボードで）。
6. 確認結果を `docs/verification-2026-12-15.md` に追記する。

### B案の自動テスト

```powershell
dotnet build KeyMux.slnx -c Release
dotnet run --project tests\KeyMux.Tests -c Release
dotnet run --project tests\KeyMux.Windows.Tests -c Release
```

- `UsJisMap`: US の `=` が JIS の `=` になる。シフト付きは `+` になる。`]` `[` `\` が US 配列どおりになる。英字は変換対象外。シフトの押し直し（Press / Release）が正しい。
- `DeviceKey`: `vid_xxxx&pid_xxxx` の抽出。同じキーボードの別コレクションは同じキー。VID/PID の無いパスは null。
- `DeviceAssignmentStore`: 保存 → 読み込みの往復。ファイルが無ければ空。
- `KeyMux.Windows.Tests`: 実機のフック経路。`RemapEngine` に US デバイスを教え込み、JIS 配列のままの Windows 上で記号キーを注入して US 配列どおりの文字になることを確認（4 件）。

### 未実施の理由

- 実機の手動確認は実装後に行う。
- `KeyMux.Windows.Tests` は他のキー入力に影響するため、トレイを止めてから走らせる。

## TODO

- [x] プローブを `scripts/probes/` に整理する
- [x] テストフレーム（コンソール式アサーションランナー）を作る
- [x] KeyMux.Core: プロファイル定義・JSON 永続化・検証を実装する
- [x] KeyMux.Core: レジストリ差分計算を実装する
- [x] KeyMux.Windows: レジストリ読み書きとバックアップを実装する
- [x] KeyMux.Windows: 配列の即時有効化を実装する
- [x] KeyMux.Windows: メニューキー→半角/全角フックを実装する
- [x] KeyMux.Tray: トレイ常駐 UI を実装する
- [x] 実機で手動確認し、結果を記録する（A案は撤回済み・実施不要）
- [x] メニューキー→半角/全角をプロファイルから独立したトグルに分離する
- [x] B案（RawInput + SendInput のデバイス別リマップ）の設計を見直す
- [x] B案: 変換表（UsJisMap）とデバイスキー抽出（DeviceKey）を実装する
- [x] B案: デバイス割り当ての永続化（devices.json）を実装する
- [x] B案: RawInput の観測と RemapEngine（LL フック + SendInput）を実装する
- [x] B案: 設定画面（SettingsForm）とトレイ配線を実装する
- [x] B案: 自動テスト（UsJisMap / DeviceKey / DeviceAssignmentStore）を追加する
- [x] B案: 実機のフック経路の自己テスト（KeyMux.Windows.Tests）を通す
- [x] B案: 実機のキーで手動確認し、結果を記録する
