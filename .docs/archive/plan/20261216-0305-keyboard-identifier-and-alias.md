---
title: "KeyMux: キーボード識別ユーティリティとエイリアス名"
summary: "RawInput で最後に打鍵したキーボードの識別子を GUI で確認できるようにし、キーボード図面で押したキーを光らせる。識別子に人間が読めるエイリアス名を登録でき、図面の US/JIS 表示も切り替えられる。"
created_at: "2026-12-16T03:05:37Z"
updated_at: "2026-12-16T03:20:00Z"
progress: "11/11"
history:
  - "../history/20261216-0305-keyboard-identifier-and-alias.md"
walkthrough:
  - "../walkthrough/20261218-0900-keyboard-identifier-alias-and-alt-fix.md"
updated_at: "2026-12-18T09:00:53Z"
---

# KeyMux: キーボード識別ユーティリティとエイリアス名

## Goal（ゴール）

1. トレイメニューから「キーボードの識別...」を開くと、**最後にキーを押したキーボード**が
   どの識別子（`vid_xxxx&pid_xxxx`）から来たのかがその場で分かる。
2. その識別子に**エイリアス名**（例: 「ロジクール」「e元素」）を登録でき、識別ユーティリティと
   設定画面の両方で識別子の代わりに表示される。
3. エイリアスは `%LOCALAPPDATA%\KeyMux\devices.json` に保存され、再起動後も残る。
4. **キーボードの図面**に押したキーが光る。図面は US / JIS の表示を切り替えられる。

## Why（意図）

- 今の `vid_046d&pid_c534` のような識別子は、人間が 2 台を見分けるには読めない。
  設定画面では 2 行の似た文字列が並ぶだけで、どちらが手元の US キーボードか分からない。
- キーを押して「これがどの行か」を確かめられれば、割り当ての取り違えが起きない。
- エイリアスがあれば、以降の設定画面・識別画面が読める言葉になる。
- 押したキーを図面で光らせると、スキャンコードの数字を読まなくても「どのキーか」が一目で分かる。
  同じ物理キーでも US と JIS では刻印が違うので、図面の表示も切り替えられるようにする。

## What（対象と範囲）

### 変更

- `src/KeyMux.Core/DeviceAssignmentStore.cs`
  - `DeviceAssignment` に `Alias`（`string?`、既定 null）を追加する。
  - JSON は `{ "deviceKey": "...", "layout": "us", "alias": "ロジクール" }`。
    `alias` が無い既存ファイルも読める（null 扱い）。
  - 保存は「読み込んだ既存の割り当てを残し、渡された分だけ更新する」マージ方式にする。
    識別ユーティリティがエイリアスだけ保存しても、他のデバイスの割り当てを消さない。
- `src/KeyMux.Tray/KeyboardIdentifierForm.cs`（新規）
  - 最後に打鍵したキーボードを大きく表示する（エイリアス、無ければ識別子）。
  - 打鍵ごとに、識別子・エイリアス・割り当て（JIS/US/無視）・キー（スキャン/VK）を更新する。
  - **キーボードの図面**を表示し、押したキーを光らせる。
  - 図面の表示を **US / JIS** で切り替える（トグル）。
  - 接続中のキーボード一覧にエイリアス入力欄と割り当てのコンボを並べ、保存できる。
  - まだ `devices.json` に無いキーボードは、初めて打鍵したときに行を追加する。
- `src/KeyMux.Core/KeyboardDiagram.cs`（新規）
  - 図面のキー定義（行・列・幅・`ScanCode`・US/JIS の刻印）を Core に置く。
  - スキャンコード → 図面のキー位置を引く表。US と JIS で刻印が違うキーは両方持つ。
  - テスト可能にするため、描画は Tray 側に分ける。
- `src/KeyMux.Tray/SettingsForm.cs`
  - 行のラベルを「エイリアス（無ければ識別子）」にし、エイリアスを編集できるようにする。
  - 保存はマージ方式（`Alias` を保持する）。
- `src/KeyMux.Tray/TrayContext.cs`
  - トレイメニューに「キーボードの識別...」を追加する。
  - `_rawInput.KeyEvent` を識別フォームへ渡す。フォームは開いている間だけ購読する。
  - フォームで保存したら `_remap.SetAssignments(_deviceStore.Load())` を呼ぶ。
- `tests/KeyMux.Tests/RemapTests.cs`
  - `DeviceAssignmentStore` のエイリアス往復、旧形式（alias 無し）の読み込み、マージ保存のテスト。
- `README.md`
  - トレイメニューの表に「キーボードの識別...」を追加し、エイリアスの説明を足す。

### スコープ外

- エイリアスによる動作の変更（表示だけ。割り当ての判断には使わない）。
- エイリアスの重複チェック・自動命名。
- キーボードの自動検出（OS は US/JIS を判別できない。従来どおり手動割り当て）。
- 図面のキー配置の完全再現（テンキー・メディアキー・ノート PC の特殊キーは対象外。
  標準的な 60%〜フルサイズの文字キーと修飾キー、矢印を描く）。
- 図面の刻印を実機のキーボードから読み取ること（US / JIS の 2 種類を切り替えるだけ）。

## How（実装方針）

- **購読はフォームが開いている間だけ**。`KeyboardIdentifierForm` は `RawInputSource` を受け取り、
  `Show` で `KeyEvent += OnKey`、`FormClosed` で `-=` する。閉じた後にハンドラが残らない。
- **UI スレッド**。RawInput の `WM_INPUT` は `RawInputWindow` のメッセージループ（UI スレッド）で
  処理されるので、フォームのコントロール更新はそのまま書ける。念のため `InvokeRequired` は見ない
  （別スレッドから来る経路がない）。
- **打鍵の表示**。`RawKeyboardEvent` の `DeviceKey` / `ScanCode` / `VKey` / `IsKeyDown` をそのまま出す。
  押下（`IsKeyDown`）だけを「最後に押した」として扱い、離鍵では表示を変えない。
- **エイリアスの保存**。`DeviceAssignmentStore.Save` をマージ方式に変える。
  既存の `DeviceAssignment` を `DeviceKey` で引き、`Alias` が null なら既存値を残す。
  空文字は「未設定」として null に正規化する。
- **表示名**。`DeviceAssignment.DisplayName`（`Alias` が空でなければ `Alias`、そうでなければ `DeviceKey`）
  を Core に置き、両フォームで同じ規則を使う。
- **キーイベントの二重購読**。`RemapEngine.Observe` は既に購読している。識別フォームは追加の購読者で、
  `RemapEngine` の動作には影響しない（`KeyEvent` は複数購読可）。
- **図面の描画**。`Panel` の `OnPaint` で、`KeyboardDiagram` のキー定義から矩形を並べて描く。
  光っているキーは塗りを変える（押下中は強調、離したら少し残す）。画像ファイルは使わない
  （外部依存なし、US/JIS の刻印切り替えも同じ定義から描ける）。
- **図面の US/JIS 切り替え**。図面のキーは物理位置（スキャンコード）で並べ、刻印だけを
  US 表 / JIS 表から引く。切り替えは表示だけで、割り当ての判断には使わない。
  既定は「最後に打鍵したキーボードの割り当て」（US 割り当てなら US 表示）にする。
- **光るキーの判定**。`RawKeyboardEvent` の `ScanCode` と `IsExtended` で図面のキーを引く。
  拡張キー（矢印・テンキーなど）は `IsExtended` を見て別のキーとして扱う。
- 参考: `src/KeyMux.Windows/RawInput.cs` の `RawKeyboardEvent`、`src/KeyMux.Tray/SettingsForm.cs` の行構成、
  `src/KeyMux.Core/UsJisMap.cs` の US/JIS 刻印の対応。

## Test Plan（検証計画）

- 自動テスト: `dotnet run --project tests\KeyMux.Tests -c Release --no-build`
  - エイリアス付きの保存 → 読み込みで `Alias` が戻る。
  - `alias` の無い旧 JSON を読むと `Alias` は null。
  - マージ保存: 既存 2 台のうち 1 台だけ渡して保存しても、もう 1 台が残る。
  - 空文字のエイリアスは null に正規化される。
  - `DisplayName` はエイリアス優先、無ければ識別子。
  - 図面: スキャンコード → キー位置が引ける。US と JIS で刻印が違うキー（`0x1A` の `@` / `[` など）が
    表示切り替えで変わる。拡張キー（矢印）は別のキーとして引ける。
- ビルド: `dotnet build KeyMux.slnx -c Release` が 0 警告 0 エラー。
- 手動確認（実機）:
  1. トレイ →「キーボードの識別...」を開く。
  2. US キーボードを 1 回押す → 表示が `vid_352d&pid_2380` になる。
  3. JIS キーボードを 1 回押す → 表示が `vid_046d&pid_c534` に変わる。
  4. エイリアスを入力して保存 → 一覧と表示が名前になる。
  5. 設定画面を開き、エイリアスが表示されていること、割り当てが保たれていることを確認。
  6. トレイを再起動してもエイリアスが残る。
  7. 図面で押したキーが光る。US / JIS の切り替えで刻印が変わる（`@` と `[` の位置など）。

## TODO

- [x] `DeviceAssignment` に `Alias` と `DisplayName` を追加する
- [x] `DeviceAssignmentStore` をマージ保存にし、旧形式を読めるようにする
- [x] `KeyboardDiagram` にキー定義とスキャンコード引きを追加する
- [x] `KeyboardIdentifierForm` を作る（最後の打鍵の表示・エイリアス編集・割り当て）
- [x] 図面を描画し、押したキーを光らせる
- [x] 図面の US / JIS 表示切り替えを入れる
- [x] `SettingsForm` にエイリアス表示と編集を入れる
- [x] `TrayContext` にメニュー項目とフォーム配線を追加する
- [x] テストを追加してビルド・テストを通す
- [x] 実機で識別・エイリアス・図面・再起動後の保持を確認する
- [x] README を更新する
