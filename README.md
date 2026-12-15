# KeyMux

US 配列と JIS 配列のキーボードを**同時に挿したまま**、それぞれのキーボードを正しい配列で使うための Windows アプリです。

Windows の配列はユーザー単位でフォアグラウンドのスレッドに適用され、物理キーボードとは結び付いていません（[docs/verification-2026-12-14.md](docs/verification-2026-12-14.md)）。KeyMux は入力経路に割り込んで、**US 割り当てのキーボードの記号キーだけ**を US 配列どおりの文字に直します。レジストリは変更しません。

> 現状: **B案（RawInput + SendInput のデバイス別リマップ）を実装済み。** 自己テスト 4 件パス。実機のキーでの手動確認は未実施です。A案（レジストリで複数配列を有効化しトレイから切り替え）は、IME の入力言語一覧に項目が増えるため撤回しました（2026-12-15）。

## 何をするか

- **キーボードごとに配列を割り当てる** — 接続中のキーボードを `vid_xxxx&pid_xxxx` で並べ、JIS / US / 無視 を選ぶ。`%LOCALAPPDATA%\KeyMux\devices.json` に保存する。
- **US キーボードの記号を直す** — US 割り当てのキーボードで、US と JIS で結果が違う記号キー（`=` `]` `[` `\` `` ` `` `;` `-` など）だけを飲み込み、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。
- **JIS キーボードは素通し** — JIS 割り当てのキーボードには触らない。
- **メニューキー → 半角/全角** — トレイメニューの独立したトグルで、メニューキー（`VK_APPS`）を半角/全角（`VK_KANJI`）として扱う。

## 仕組み

### デバイスの判別

- RawInput（`RIDEV_INPUTSINK`）の `hDevice` → デバイスパスから `vid_xxxx&pid_xxxx` を取り出す。同じキーボードの複数コレクション（`MI_00` / `MI_01&Col01` など）は同じキーにまとまる。
- OS は US/JIS を自動判別できない。HID の国コードは両方 `0x0C`（ハンガリー）で、配列はユーザー単位のため。**初回だけ手動で指定する。**

### 変換の流れ

実測で分かった制約が 2 つあります（[docs/verification-2026-12-15.md](docs/verification-2026-12-15.md) §8）。

- LL キーボードフックはキーを飲み込めるが、どのデバイスから来たかは分からない。
- RawInput はデバイスが分かるが、**フックで飲み込んだ入力は届かない**。
- `RIDEV_NOLEGACY` を付けると、`SendInput` の注入までアプリに届かなくなる。

このため KeyMux は次の形にしています。

1. RawInput で「最後に打鍵したデバイス」を覚えておく。文字キーや修飾キーは飲み込まないので、打鍵のたびにデバイスが更新される。
2. LL フックが記号キーを飲み込むとき、そのデバイスの割り当てを見る。
3. US 割り当てなら、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。
4. 注入には `dwExtraInfo = 0x4B4D0002` のマーカーを付け、フックが自分の注入を再処理しないようにする。
5. シフトの押し直しは、実際に押されている側（左/右）を触る。

拡張スキャンコード（E0 付き）は変換対象にしません。Fn+W の矢印トグルはファームウェア側で完結するので素通しです。

## 構成

```
keymux/
  src/
    KeyMux.Core/        DeviceLayout, DeviceKey, UsJisMap, DeviceAssignmentStore,
                        プロファイル定義、JSON 永続化、検証、レジストリ差分計算
    KeyMux.Windows/     RawInputSource, RawInputWindow, RemapEngine, MenuKeyHook,
                        A案の残り（レジストリ読み書き、バックアップ、配列の有効化）
    KeyMux.Tray/        WinForms トレイ常駐、SettingsForm（キーボードの割り当て）
  tests/
    KeyMux.Tests/           変換表・デバイスキー・割り当て保存・差分計算のテスト
    KeyMux.Windows.Tests/   実機のフック経路の自己テスト
  scripts/probes/      実機検証用のプローブ
  docs/                実機検証の記録
```

.NET 10 / WinForms。外部 NuGet パッケージなし。

## ビルドと実行

```powershell
dotnet build KeyMux.slnx -c Release
dotnet run --project tests/KeyMux.Tests -c Release
dotnet run --project tests/KeyMux.Windows.Tests -c Release
./scripts/Publish.ps1
Start-Process ./artifacts/publish/KeyMux.Tray/KeyMux.Tray.exe
```

`KeyMux.Windows.Tests` は実機のフック経路を使うため、他のキー入力に影響します。トレイを止めてから走らせてください。

## 操作

1. トレイの KeyMux アイコンを右クリック。
2. 「キーボードの割り当て...」を開く。接続中のキーボードが `vid_xxxx&pid_xxxx` で並ぶ。
3. 各キーボードに JIS / US / 無視 を選んで保存。`devices.json` に保存され、すぐ反映される。
4. 「メニューキーを半角/全角にする」で、メニューキー → 半角/全角のトグルを切り替える。
5. 「終了」で常駐を終える。

## メニューキー → 半角/全角

US 配列のキーボードには半角/全角キーがありません。KeyMux は **トレイメニューのトグル
「メニューキーを半角/全角にする」がオンのとき**、メニューキー（`VK_APPS`）を半角/全角（`VK_KANJI`）として扱います。
このトグルは配列の割り当てとは独立していて、割り当てを変えても状態は変わりません。

- `WH_KEYBOARD_LL` フックで `VK_APPS` の down/up を飲み込み、down で `VK_KANJI` を `SendInput` する。
- 注入する入力には `dwExtraInfo` のマーカー `0x4B4D0001` を付け、フックが自分の注入を再処理しない。
- メニューキー本来の機能（コンテキストメニュー）は失われる。
- トグルの状態は `profiles.json` に保存され、起動時に反映される。
- IME 非対応ウィンドウ（例: WinUI のメモ帳）では切り替わらない。

経路の実測は [docs/verification-2026-12-15.md](docs/verification-2026-12-15.md) §7。

## レジストリの扱い（A案・撤回済み）

A案は `HKCU\Keyboard Layout` の `Preload` / `Substitutes` を書き換えて複数配列を同時に有効化し、トレイから切り替える方式でした。IME の入力言語一覧に項目が増えるため撤回しました。実装（`LayoutRegistry` / `BackupStore` / `LayoutSwitcher` / `LayoutDiff`）は残っていますが、トレイメニューからは呼び出していません。復元（「元の設定に戻す」）は 2026-12-15 に撤去しました。

B案はレジストリを変更しません。

## 安全側の設計

- レジストリは触らない（B案）。
- 注入には `dwExtraInfo` のマーカーを付け、自分の注入を再処理しない。
- 変換対象のキーは keydown を飲み込み、keyup を素通しして届く WM_INPUT でデバイスを確定してから注入する。打鍵の順序は崩さない。
- Ctrl / Alt / Win と同時押しのショートカットは触らない。
- 拡張スキャンコード（E0 付き）は変換しない。

## 2 台同時接続の実測（2026-12-15）

US キーボードと JIS キーボードを同時に挿した状態で実測しました。詳細は
[docs/verification-2026-12-15.md](docs/verification-2026-12-15.md)。

- 配列は 2 台挿しても増えない（`04110411` のまま）。両方に JIS 配列が適用される。
- **RawInput は 2 台を別デバイスとして区別できる。** `hDevice` → デバイスパスで `VID_046D&PID_C534`（JIS）と `VID_352D&PID_2380`（US）を分けられた。
- US キーボードの記号キーは JIS 配列で解釈される（`=` → `^`、`]` → `[`、`` ` `` → `@`）。
- JIS 固有スキャン（0x73 ろ / 0x7D ¥）は JIS キーボードからだけ来る。

## 未確定

- 実機のキーでの手動確認（US キーボードの実打鍵、設定画面からの割り当て）。
- IME（日本語入力）との相互作用。US キーボードで日本語を打つ場合の挙動。
- 副コレクション（`MI_01`）の重複イベントの扱い。

## ライセンス

未定。
