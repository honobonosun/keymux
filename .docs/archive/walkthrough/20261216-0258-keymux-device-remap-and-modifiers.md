---
title: "KeyMux: デバイス別リマップ・修飾キー割り当て・スタートアップの完了記録"
summary: "B案（デバイス別リマップ）とメニューキー/Alt の修飾キー割り当て、スタートアップ登録、README/MIT ライセンスまで実装・検証した。"
created_at: "2026-12-16T02:58:04Z"
plan:
  - "../plan/20261215-0821-keymux-a-tray-switch-and-menu-key.md"
history:
  - "../history/20261215-0821-keymux-a-tray-switch-and-menu-key.md"
---

# KeyMux 完了記録

## 何をしたか

2026-12-15〜16 にかけて、KeyMux を「物理キーボードごとに配列を割り当てる」形に仕上げた。

- A案（レジストリで複数配列を有効化しトレイから切り替え）は IME の入力言語一覧に項目が増えるため撤回。
- B案（RawInput + SendInput のデバイス別リマップ、レジストリ変更なし）を実装。
- メニューキー → 半角/全角の独立トグル、メニューキー / Alt を修飾キーにした音量・再生・矢印の割り当て。
- トレイの多重起動防止、メニューを `NotifyIcon.ContextMenuStrip` に持たせる修正、スタートアップ登録。
- README と MIT ライセンス。

## 変更したファイル

- `src/KeyMux.Core/`: `UsJisMap`, `DeviceKey`, `DeviceLayout`, `DeviceAssignmentStore`, `MenuChordMap`, `ProfileStore`（`MenuKeyAsKanji` / `AltAsModifier`）
- `src/KeyMux.Windows/`: `RawInput`, `RawInputWindow`, `RemapEngine`, `MenuKeyHook`, `StartupRegistration`, A案の残り（`LayoutRegistry` / `BackupStore` / `LayoutSwitcher`）
- `src/KeyMux.Tray/`: `TrayContext`（トレイメニュー 5 項目）, `SettingsForm`, `Program`（単一インスタンス）
- `tests/`: `KeyMux.Tests`（92 件）, `KeyMux.Windows.Tests`（17 件）
- `scripts/probes/`: 実機検証用のプローブ（`probe-hook-queue.ps1`, `probe-swallow-downonly.ps1`, `probe-menu-modifier.ps1`, `probe-menu-chord-log.ps1`, `probe-alt-modifier.ps1` など）
- `README.md`, `LICENSE`

## 検証

- `dotnet build KeyMux.slnx -c Release` → 0 警告 0 エラー
- `dotnet run --project tests/KeyMux.Tests -c Release` → 92 件パス
- `dotnet run --project tests/KeyMux.Windows.Tests -c Release` → 17 件パス
  - US の `=` `]` `[` `\` が US 配列どおりに入る
  - JIS の半角/全角が `` ` `` にならない
  - メニューキーの注入（タグ `0x4B4D0001`）を再処理しない
  - `menu+q` で音量が下がる（0.500 → 0.480）
  - `menu+A` は半角/全角を出さない
  - `alt+q` で音量が下がる（0.500 → 0.480）
  - `alt+Tab` はリマップされない
  - `StartupRegistration` の登録/解除/トグル
- `scripts/Publish.ps1` → `artifacts/publish/KeyMux.Tray` へ publish 成功
- 実機確認: US キーボードの記号が US 配列どおりに入る。JIS キーボードは従来どおり。
  メニューキー単独の半角/全角が動く（離した瞬間）。ロジクールのメニューキー + Q で音量が下がる。

## 実測で分かったこと

- LL フックはキーを飲み込めるが、デバイスは分からない。
- RawInput はデバイスが分かるが、フックで飲み込んだ入力は届かない。
- フック時点では同じキーの `WM_INPUT` はまだ届いていない（keydown のフック時は 0 件、keyup 時は 1 件）。
- `RIDEV_NOLEGACY` を付けると `SendInput` の注入までアプリに届かなくなる。
- 半角/全角（`scan=0x29, vk=0x19`）は US の `` ` `` と同じスキャンで、区別できるのはデバイスだけ。
- e元素 CK611 はメニューキーが Fn2 を兼ねており、押下中は他のキーが PC に届かない。
- Alt は素通ししても RawInput でデバイスが分かるので、デバイス限定の修飾キーにできる。

## 残課題

- IME（日本語入力）との相互作用の確認。
- 副コレクション（`MI_01`）の重複イベントの扱い。
- 修飾キーを GUI から選べるようにするか（今はメニューキー / Alt の 2 つが固定）。
- e元素 CK611 でメニューキーのコードを使う手段（Fn2 を無効化する方法がない）。
