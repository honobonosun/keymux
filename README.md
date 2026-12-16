# KeyMux

US 配列と JIS 配列のキーボードを**同時に挿したまま**、それぞれのキーボードを正しい配列で使うための Windows アプリです。

Windows の配列はユーザー単位でフォアグラウンドのスレッドに適用され、物理キーボードとは結び付いていません（[docs/verification-2026-12-14.md](docs/verification-2026-12-14.md)）。KeyMux は入力経路に割り込んで、**US 割り当てのキーボードの記号キーだけ**を US 配列どおりの文字に直します。レジストリは変更しません。

## 何をするか

- **キーボードごとに配列を割り当てる** — 接続中のキーボードを `vid_xxxx&pid_xxxx` で並べ、JIS / US / 無視 を選ぶ。`%LOCALAPPDATA%\KeyMux\devices.json` に保存する。
- **US キーボードの記号を直す** — US 割り当てのキーボードで、US と JIS で結果が違う記号キー（`=` `]` `[` `\` `` ` `` `;` `-` など）だけを飲み込み、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。
- **JIS キーボードは素通し** — JIS 割り当てのキーボードには触らない。
- **メニューキー → 半角/全角** — トレイメニューの独立したトグルで、メニューキー（`VK_APPS`）を半角/全角（`VK_KANJI`）として扱う。
- **メニューキー / Alt を修飾キーにする** — 音量・再生・矢印を、修飾キー + 文字キーで出す（下記）。
- **PC 起動時に自動で立ち上げる** — トレイメニューのトグルで `HKCU\...\Run` に登録/解除する。

## 仕組み

### デバイスの判別

- RawInput（`RIDEV_INPUTSINK`）の `hDevice` → デバイスパスから `vid_xxxx&pid_xxxx` を取り出す。同じキーボードの複数コレクション（`MI_00` / `MI_01&Col01` など）は同じキーにまとまる。
- OS は US/JIS を自動判別できない。HID の国コードは両方 `0x0C`（ハンガリー）で、配列はユーザー単位のため。**初回だけ手動で指定する。**

### 変換の流れ

実測で分かった制約（[docs/verification-2026-12-15.md](docs/verification-2026-12-15.md) §8）。

- LL キーボードフックはキーを飲み込めるが、どのデバイスから来たかは分からない。
- RawInput はデバイスが分かるが、**フックで飲み込んだ入力は届かない**。
- フックが呼ばれた時点では、同じキーの `WM_INPUT` はまだ届いていない（keyup のフック時には keydown の分が届いている）。
- `RIDEV_NOLEGACY` を付けると、`SendInput` の注入までアプリに届かなくなる。

このため KeyMux は次の形にしています。

1. US と JIS で結果が違うキーは、keydown を飲み込んで保留する。
2. keyup は素通しし、届いた `WM_INPUT` でデバイスを確定する。
3. US 割り当てなら、JIS 配列で同じ文字を出す `(VK, スキャン, シフト)` を `SendInput` で注入する。違えば元のキーを送り直す。
4. 保留は keydown の順に並べ、先頭から確定させる（打鍵の順序を崩さない）。一定時間 `WM_INPUT` が来なければ元のキーとして送り直す。
5. 注入には `dwExtraInfo = 0x4B4D0002` のマーカーを付け、フックが自分の注入を再処理しないようにする。
6. シフトの押し直しは、実際に押されている側（左/右）を触る。

拡張スキャンコード（E0 付き）は変換対象にしません。Ctrl / Alt / Win と同時押しのショートカットは触りません。

## 構成

```
keymux/
  src/
    KeyMux.Core/        DeviceLayout, DeviceKey, UsJisMap, MenuChordMap,
                        DeviceAssignmentStore, プロファイル定義, JSON 永続化,
                        検証, レジストリ差分計算
    KeyMux.Windows/     RawInputSource, RawInputWindow, RemapEngine, MenuKeyHook,
                        StartupRegistration, A案の残り（レジストリ読み書き等）
    KeyMux.Tray/        WinForms トレイ常駐, SettingsForm（キーボードの割り当て）
  tests/
    KeyMux.Tests/           変換表・コード表・デバイスキー・割り当て保存のテスト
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

トレイの KeyMux アイコンを右クリックすると、次のメニューが出ます。

| メニュー | 内容 |
|---|---|
| メニューキーを半角/全角にする | メニューキー（`VK_APPS`）を半角/全角として扱うトグル |
| Alt を修飾キーにする | Alt + 文字キーで音量・再生・矢印を出すトグル |
| PC 起動時に自動で立ち上げる | `HKCU\...\Run` への登録/解除 |
| キーボードの割り当て... | 接続中のキーボードに JIS / US / 無視 を選ぶ |
| 終了 | 常駐を終える |

トグルの状態は `%LOCALAPPDATA%\KeyMux\profiles.json` に保存され、起動時に反映されます。

## メニューキー → 半角/全角

US 配列のキーボードには半角/全角キーがありません。KeyMux は **トレイメニューのトグル
「メニューキーを半角/全角にする」がオンのとき**、メニューキー（`VK_APPS`）を半角/全角（`VK_KANJI`）として扱います。
このトグルは配列の割り当てとは独立していて、割り当てを変えても状態は変わりません。

- `WH_KEYBOARD_LL` フックで `VK_APPS` の down/up を飲み込み、**離したとき**に `VK_KANJI` を `SendInput` する。
- メニューキーを押している間に他のキーが押されたら、その押下は「修飾キーとして使った」とみなし、半角/全角は出さない。
- 注入する入力には `dwExtraInfo` のマーカー `0x4B4D0001` を付け、フックが自分の注入を再処理しない。
- メニューキー本来の機能（コンテキストメニュー）は失われる。
- IME 非対応ウィンドウ（例: WinUI のメモ帳）では切り替わらない。

経路の実測は [docs/verification-2026-12-15.md](docs/verification-2026-12-15.md) §7。

## 修飾キー + 文字キーの割り当て

メニューキー、または Alt を修飾キーとして、次の組み合わせを割り当てています。

| コード | 出力 |
|---|---|
| 修飾 + Tab | 音量ミュート |
| 修飾 + Q | 音量ダウン |
| 修飾 + W | 音量アップ |
| 修飾 + E | 再生コントロール 戻る |
| 修飾 + R | 再生 / 一時停止 |
| 修飾 + T | 次 |
| 修飾 + J / K / L / I | カーソル左 / 下 / 右 / 上 |

メディアと矢印は拡張キー（`KEYEVENTF_EXTENDEDKEY`）で送ります。

### Alt を修飾キーにする場合

- **Alt は飲み込みません**（素通し）。Alt+Tab などの Windows のショートカットを壊さないためです。
- RawInput で「Alt を押したデバイス」を追跡し、そのデバイスが US 割り当てのときだけ、コードのキー（Q など）を飲み込みます。
- **Alt + Tab はコードにしません**（Alt+Tab を残す）。
- 飲み込んだキーは keyup も飲み込みます。

### メニューキーを修飾キーにする場合の制約

一部のキーボード（例: e元素 CK611）はメニューキーが Fn2（発光制御）を兼ねており、
**メニューキーを押している間は他のキーが PC に届きません**。この場合、メニューキーのコードは
動きません（メニューキー単独の半角/全角は動きます）。Alt を修飾キーにすれば回避できます。

## レジストリの扱い（A案・撤回済み）

A案は `HKCU\Keyboard Layout` の `Preload` / `Substitutes` を書き換えて複数配列を同時に有効化し、トレイから切り替える方式でした。IME の入力言語一覧に項目が増えるため撤回しました。実装（`LayoutRegistry` / `BackupStore` / `LayoutSwitcher` / `LayoutDiff`）は残っていますが、トレイメニューからは呼び出していません。復元（「元の設定に戻す」）は 2026-12-15 に撤去しました。

B案はレジストリを変更しません。書き込むのは、スタートアップ登録のトグルをオンにしたときの `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` の `KeyMux` 値だけです。

## 安全側の設計

- レジストリは触らない（B案）。スタートアップ登録は `HKCU\...\Run` の 1 値のみ。
- 注入には `dwExtraInfo` のマーカーを付け、自分の注入を再処理しない。
- 変換対象のキーは keydown を飲み込み、keyup を素通しして届く `WM_INPUT` でデバイスを確定してから注入する。打鍵の順序は崩さない。
- Ctrl / Alt / Win と同時押しのショートカットは触らない。
- 拡張スキャンコード（E0 付き）は変換しない。
- トレイは多重起動しない（名前付きミューテックス `Local\KeyMux.Tray.SingleInstance`）。

## 2 台同時接続の実測（2026-12-15）

US キーボードと JIS キーボードを同時に挿した状態で実測しました。詳細は
[docs/verification-2026-12-15.md](docs/verification-2026-12-15.md)。

- 配列は 2 台挿しても増えない（`04110411` のまま）。両方に JIS 配列が適用される。
- **RawInput は 2 台を別デバイスとして区別できる。** `hDevice` → デバイスパスで `VID_046D&PID_C534`（JIS）と `VID_352D&PID_2380`（US）を分けられた。
- US キーボードの記号キーは JIS 配列で解釈される（`=` → `^`、`]` → `[`、`` ` `` → `@`）。
- JIS 固有スキャン（0x73 ろ / 0x7D ¥）は JIS キーボードからだけ来る。

## 未確定

- IME（日本語入力）との相互作用。US キーボードで日本語を打つ場合の挙動。
- 副コレクション（`MI_01`）の重複イベントの扱い。
- 修飾キーを GUI から選べるようにするか（今はメニューキー / Alt の 2 つが固定）。

## ライセンス

MIT License. 詳細は [LICENSE](LICENSE) を参照。

- 作者: Honobono
- 開発支援: Perch AI Terminal（AI-assisted）
