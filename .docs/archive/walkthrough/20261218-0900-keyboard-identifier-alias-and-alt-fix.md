---
title: "KeyMux: キーボード識別・エイリアス・Alt 飲み込み方式・トレイアイコンの完了記録"
summary: "キーボード識別ユーティリティ（図面・US/JIS 切り替え・エイリアス）を完成させ、実機 7 ステップと再起動確認を Pass。あわせて Alt を飲み込む方式へ変更し、トレイ/exe アイコンを追加した。"
created_at: "2026-12-18T09:00:53Z"
plan:
  - "../plan/20261216-0305-keyboard-identifier-and-alias.md"
history:
  - "../history/20261216-0305-keyboard-identifier-and-alias.md"
---

# KeyMux 完了記録: 識別ユーティリティ・エイリアス・Alt 修正・アイコン

## 何をしたか

2026-12-16〜18 にかけて、2 作業を仕上げた。

1. **キーボード識別ユーティリティとエイリアス**（plan 20261216-0305）: トレイから開ける識別フォーム、最後に打鍵したキーボードの識別子表示、エイリアス名の登録・表示、キーボード図面での押下キーのハイライトと US/JIS 刻印切り替え。
2. **Alt を飲み込む方式への変更とアイコン追加**: 素通しだと注入した矢印に Alt が付き IME の候補選択に使えない問題の修正。トレイ/exe 用の `KeyMux.ico` 追加。

コミット: `957928c`（fix: Alt）、`80b2572`（feat: アイコン）、`c5fc9eb`（chore: SVG・プロブ）、`071c756`（docs: 反映）。

## Changes made

- `src/KeyMux.Windows/RemapEngine.cs`: Alt を飲み込む方式。直前に打鍵したデバイス（`_lastDeviceKey`）が US 割り当てのときだけ修飾キー化。コード表にないキーは Alt を注入して素通し（Alt+Tab / Alt+F4 温存）。押しっぱなし対策（`CheckAltState`、2 秒見張り、キー離脱時解放）。
- `tests/KeyMux.Windows.Tests/Program.cs`: `KeyLogBox` でアプリに届いたキーと修飾キーを記録し、alt+j が Alt なし、alt+Tab が Alt 付き（WM_SYSKEYDOWN）で届くことを検証。
- `src/KeyMux.Tray/KeyMux.ico`（新規）、`KeyMux.Tray.csproj`（`ApplicationIcon`）、`TrayContext.cs`（`NotifyIcon` を `ExtractAssociatedIcon` に）。
- `assets/tray-icons/`（新規）: 元 SVG 6 種と `compare.html`。
- `scripts/probes/probe-modal-hook.ps1`（新規）: モーダルダイアログ中も LL フックが飛ぶかの実測プロブ。
- `.gitignore`: `.perch/` 追加。ビルド途中の `artifacts/` を削除（実行中プロセスの停止後）。
- `.docs/`: design / README / history を更新。

## What was tested

- 自動テスト: `tests/KeyMux.Tests`・`tests/KeyMux.Windows.Tests`（実機のフック経路）— パス。
- 実機 7 ステップ（Test Plan）: トレイ →「キーボードの識別...」、US/JIS 切替での識別子表示、エイリアス保存と表示、設定画面での割り当て維持、図面のハイライトと US/JIS 刻印切り替え — 実機で Pass。
- 再起動確認: `devices.json` に 3 台のエイリアス（E-YOOSO CK611 [us] / Logitech K295 [ignore] / Hantman Mini [us]）がある状態でトレイを再起動し、3 台のエイリアスと割り当てとも残存。

## Validation results

- 自動テスト・実機確認・再起動確認すべて Pass。TODO 11/11。
- 残る既知の制約（仕様として受容済み）: e元素 CK611 はメニューキー（Fn2）押下中に他のキーが届かない。

## Media

省略（スクリーンショット未取得。UI 動作は実機確認済み）。