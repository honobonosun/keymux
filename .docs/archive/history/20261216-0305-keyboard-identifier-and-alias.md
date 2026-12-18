---
title: "キーボード識別ユーティリティとエイリアス名の経緯"
summary: "識別子が人間に読めないため、最後に打鍵したキーボードを GUI で確認するユーティリティと、識別子へのエイリアス名登録を計画・実装し、実機確認まで完了。あわせて Alt を飲み込む方式へ変更し、トレイ/exe アイコンを追加した。"
created_at: "2026-12-16T03:05:37Z"
plan:
  - "../plan/20261216-0305-keyboard-identifier-and-alias.md"
walkthrough:
  - "../walkthrough/20261218-0900-keyboard-identifier-alias-and-alt-fix.md"
---

# キーボード識別ユーティリティとエイリアス名の経緯

## 概要

`vid_xxxx&pid_xxxx` の識別子は人間には区別できない。最後にキーを押したキーボードがどの識別子から来たのかを GUI で確かめるユーティリティと、識別子にエイリアス名を登録して視認性を上げる機能を計画した。実装はまだ。

## 経緯

### E001 計画の作成（2026-12-16）

- ユーザーから 2 つのアイデアが出た: (1) 最後にキーを押したキーボードがどの識別子から来たのかを GUI で確かめるユーティリティ、(2) 識別子に人間が分かりやすいエイリアス名を登録し、識別ユーティリティに埋め込む。
- 現状を確認: `SettingsForm` は `RawInputSource.EnumerateKeyboards()` の `DeviceKey` をそのまま並べ、割り当て（JIS/US/無視）を選ばせるだけ。エイリアスは無い。`DeviceAssignmentStore` は `DeviceAssignment(DeviceKey, Layout)` の配列を `devices.json` に保存する。
- 方針: `DeviceAssignment` に `Alias` を追加し、`devices.json` に保存する。識別フォームは `RawInputSource.KeyEvent` を開いている間だけ購読し、最後の押下の `DeviceKey` を表示する。保存はマージ方式にして、識別フォームがエイリアスだけ保存しても他の割り当てを消さない。
- 計画書: `../plan/20261216-0305-keyboard-identifier-and-alias.md`（TODO 0/8）。

### E002 図面の追加（2026-12-16）

- ユーザーから追加: 「どのキーが押されたか分かり易くなるようにビジョン重視にする。キーボードの図面があれば良いかも。あー、その場合、US/JISの表示切り替えも要るか。」
- 方針: 識別フォームにキーボードの図面を描き、押したキーを光らせる。図面は物理位置（スキャンコード）で並べ、刻印だけを US 表 / JIS 表から引く。切り替えは表示だけで、割り当ての判断には使わない。既定は最後に打鍵したキーボードの割り当て。
- 描画は `Panel.OnPaint` で矩形を並べる（画像ファイルなし、外部依存なし）。キー定義は `KeyboardDiagram` として Core に置き、テスト可能にする。
- スコープ外: テンキー・メディアキー・ノート PC の特殊キーの完全再現。
- 計画書を更新: Goal 4 を追加、TODO を 11 項目に。

### E003 Alt を飲み込む方式へ変更（2026-12-18）

- 素通し方式だと注入した矢印に Alt が付き（Alt+矢印）、IME の候補選択に使えない problem が見つかった。`RemapEngine` で Alt を飲み込む方式に変更。
- 飲み込むと RawInput で Alt のデバイスが分からなくなるため、直前に打鍵したデバイス（`_lastDeviceKey`）が US 割り当てのときだけ修飾キーとして扱う。
- コード表にないキー（Tab など）は、そのときだけ Alt を注入して素通しし、Alt+Tab / Alt+F4 を残す。
- Alt 押しっぱなし対策: きっかけのキーを離したら注入 Alt も離し、2 秒の見張り（`CheckAltState`）で強制解放。自己テスト（`tests/KeyMux.Windows.Tests/Program.cs`）に alt+j が Alt なしで届くこと、alt+Tab が Alt 付きで届くことを追加。
- 詳細は `.docs/design/keymux-architecture.md` の Alt 節。

### E004 トレイアイコンと exe アイコンの追加（2026-12-18）

- トレイと exe のアイコンが既定のままだったため、`assets/tray-icons/` の SVG 候補から `src/KeyMux.Tray/KeyMux.ico` を作成し、`ApplicationIcon` と `NotifyIcon`（`ExtractAssociatedIcon`）に設定。
- 確認用のプロブ `scripts/probes/probe-modal-hook.ps1`（モーダルダイアログ中も LL フックが飛ぶかの確認）をリポジトリに残す。
- `.gitignore` に `.perch/` を追加。ビルド途中の `artifacts/` は削除済み（実行中の publish 版を止めてから）。

### E005 実機確認の完了（2026-12-18）

- publish した新ビルド（Alt 飲み込み方式・新アイコン inclusion）で Test Plan の 7 ステップを実機確認。識別・エイリアス・図面・US/JIS 切り替えはすべて Pass。
- 再起動確認: `devices.json` に 3 台のエイリアス（E-YOOSO CK611 / Logitech K295 / Hantman Mini）と割り当てがある状態でトレイを再起動し、3 台とも残存、割り当て（us / ignore / us）も不変。
- TODO 11/11 完了。詳細は `../walkthrough/20261218-0900-keyboard-identifier-alias-and-alt-fix.md`。
