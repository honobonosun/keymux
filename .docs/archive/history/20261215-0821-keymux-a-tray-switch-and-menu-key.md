---
title: "KeyMux A案とメニューキー変換の実装計画の経緯"
summary: "2台同時接続の実測からA案(トレイ切り替え)とメニューキー→半角/全角を採用し実装したが、IMEの入力言語一覧に項目が増えるUX問題でA案を撤回。B案(デバイス別リマップ)を実装し、自己テスト4件パス。"
created_at: "2026-12-15T08:21:45Z"
updated_at: "2026-12-16T03:00:00Z"
plan:
  - "../plan/20261215-0821-keymux-a-tray-switch-and-menu-key.md"
walkthrough:
  - "../walkthrough/20261216-0258-keymux-device-remap-and-modifiers.md"
---

# KeyMux A案とメニューキー変換の実装計画の経緯

## 概要

2026-12-15、US キーボードを追加接続した状態で実測し、A案（複数配列を同時有効化しトレイから切り替える）とメニューキー→半角/全角の実装計画を立てた。B案（デバイスごとの配列固定）は実現可能と確認したがスコープ外にした。

## 経緯

### E001 2台同時接続の実測（2026-12-15）

- US キーボード（`VID_352D&PID_2380`）を追加接続。JIS はロジクール `VID_046D&PID_C534`。
- 配列は `04110411` の 1 本のまま。`Preload` も `GetKeyboardLayoutList` も増えない。
- RawInput は 2 台を別デバイスとして区別できた（`hDevice` → デバイスパス）。
- US キーボードの記号は JIS 配列で解釈される（`=` → `^`、`]` → `[`、`` ` `` → `@`）。
- JIS 固有スキャン（0x73 ろ / 0x7D ¥）は JIS キーボードからだけ来る。
- 記録: `docs/verification-2026-12-15.md` §1〜§5。

### E002 メニューキー→半角/全角の経路確認（2026-12-15）

- 要件は「メニューキー（US/JIS 両方にある）を半角/全角として使う」。
- メニューキーは `VK_APPS`（0x5D）、スキャン 0x5D、拡張フラグ付き。US キーボードでは `MI_01&Col01` コレクションから来る。
- LL キーボードフックが RawInput より 1〜2ms 先に来る。相関可能。
- LL フックで VK_APPS を飲み込み、`SendInput` で VK_KANJI（0x19）を注入すると IME が切り替わった（合成 VK_APPS で自己テスト、`ime 0 → 1 → 0`）。
- 途中の観測ミス: IME 状態をフォームのトップレベルハンドルで見ていたため `imc=NULL` になっていた。フォーカスされた子ウィンドウのハンドルに変えて解決。
- 記録: `docs/verification-2026-12-15.md` §7。

### E003 方針の決定（2026-12-15）

- ユーザー要望: トレイで JIS/US を切り替えたい。US キーボードのときにメニューキーを半角/全角に割り当てたい。
- A案（トレイ切り替え）を先に実装する。レジストリだけで完結し、実装が小さく危険も少ない。
- B案（RawInput + SendInput のデバイス別リマップ層）は実現可能と確認したが、IME との相性が最大のリスクのためスコープ外。設計案として plan に残す。
- テストの仕組みを先に作る（外部 NuGet なしのコンソール式アサーションランナー）。
- プローブは `scripts/probes/` に整理し、探索版は削除する。

### E004 実装（2026-12-15）

- プローブを `scripts/probes/` に整理（6 本を残し、探索版 8 本を削除）。
- テストフレームを先に構築: `tests/KeyMux.Tests` のコンソール式アサーションランナー。
- `KeyMux.Core`: `KeyboardLayoutProfile` / `RegistryState` / `ManagedEntries` / `LayoutDiff` / `Validation` / `ProfileStore`。
- `KeyMux.Windows`: `LayoutRegistry` / `BackupStore` / `LayoutActivator` / `MenuKeyHook` / `LayoutSwitcher`。
- `KeyMux.Tray`: `TrayContext`（NotifyIcon + 右クリックメニュー）。
- ビルド成功（0 警告 0 エラー）。テスト 29 件すべて通過。トレイ exe は起動して 3 秒安定を確認。
- 未実施: 実機での手動確認（トレイからの切り替え、メニューキー→半角/全角）。

### E005 A案の却下と実験残骸の除去（2026-12-15）

- ユーザーが A案（`Preload` に `00000409` を追加）を実機確認したところ、IME の入力言語一覧に「English (US)」が増え、UX が悪いと判断した（「IMEにUSを追加したね。これはとても面倒だ。悪いUXだ。」）。
- 切り替え実験で読み込んだ合成 HKL（`0x04090411`、言語 0411・配列 0409）がセッションに残り、IME の一覧に「日本語US」が表示された。ユーザーから「なんじゃこりゃあああ」「IMEの選択に変な日本語項目が増えたぞ！！」と指摘。
- 対応: 合成 HKL を `UnloadKeyboardLayout` でアンロードし、`Preload` を `1=00000411` のみ、`Substitutes` を空に戻した。読み込み済みは `0x04110411` のみ。`profiles.json` の `activeProfileId` と `managed` もリセット。
- 判明したこと:
  - `Substitutes` で `00000411` → `00000409` に差し替え、`LoadKeyboardLayout("00000411", KLF_ACTIVATE | KLF_SUBSTITUTE_OK)` を呼ぶと HKL `0x04090411`（言語は日本語・配列は US）が得られる。ただしこれは読み込み済みレイアウトとして一覧に現れる（「日本語US」）。
  - `Preload` に `00000409` を足すと「English (US)」が増える。
  - つまり A案（HKL を増やす方式）は、どの経路でも IME の一覧に項目が増える。要件「IME は常に使用する」「一覧を増やさない」を満たせない。
- 方針: A案を撤回し、B案（RawInput + SendInput のデバイス別リマップ、レジストリ変更なし）を再検討する。ユーザーの判断待ち。

### E006 メニューキー→半角/全角を独立トグルに分離（2026-12-15）

- ユーザー指示: 「キーボードのメニューキーを半角／全角キーにする機能はトグルで独立させて」。
- 変更前: `KeyboardLayoutProfile.MenuKeyAsKanji` でプロファイルごとに持ち、`SwitchTo` がプロファイルの値でフックを上書きしていた。
- 変更後: `ProfileDocument.MenuKeyAsKanji` に移し、トレイメニューの独立項目「メニューキーを半角/全角にする」で切り替える。`SwitchTo` はフックに触らない。起動時に `ApplyMenuKeyToggle` で保存値を反映。
- ビルド成功（0 警告 0 エラー）、テスト 31 件パス（トグル独立の検証を追加）。
- ユーザー質問「PowerToys と同じアプローチ？」への回答: PowerToys Keyboard Manager は LL キーボードフック + SendInput でリマップし、デバイスは区別しない（`microsoft.github.io/PowerToys` の Keyboard Manager ドキュメント）。KeyMux のメニューキー変換は同じ LL フック + SendInput の系。B案は RawInput でデバイスを判別する点が異なる。

### E007 トレイメニューの修正と多重起動の抑止（2026-12-15）

- ユーザー指摘「メニューがウィンドウになって出てくる」: `ContextMenuStrip` を右クリックのたびに作って所有者なしで `Show` していたのが原因。`NotifyIcon.ContextMenuStrip` に 1 つ持たせて OS に開かせる形に直した。チェック状態は `Opening` とトグル直後に反映。撤回済みの A案のプロファイル切り替え項目はメニューから外した。
- ユーザー指摘「多重起動できてしまう」: 3 プロセスが同時に動いていた（LL フックが二重になる）。`Program.Main` に名前付きミューテックス `Local\KeyMux.Tray.SingleInstance` を追加し、2 つ目以降は `WaitOne(0)` が false なら何も表示せず `return` する（ユーザー指示「起動済みなら無言で落ちること」）。
- 検証: 1 つ目 pid=51928 は生存、2 つ目 pid=50384 は即終了（exited=True）。ビルド 0 警告 0 エラー、テスト 31 件パス。

### E008 B案（RawInput + SendInput のデバイス別リマップ）の実装（2026-12-15）

- ユーザー指示: 「B案行ってみよう。GUIも必要になるね。」
- 実測で設計の制約が 2 つ確定した（`docs/verification-2026-12-15.md` §8）:
  - LL フックがキーを飲み込むと `WM_INPUT` は届かない（注入入力・実機のキー両方で確認）。
  - `RIDEV_NOLEGACY` を付けると `SendInput` の注入までアプリに届かなくなる（VK 注入・スキャン注入とも）。
- この制約から方式を決めた: RawInput で「最後に打鍵したデバイス」を覚えておき、LL フックが飲み込むときにそのデバイスの割り当てを見る。文字キー・修飾キーは飲み込まないので、打鍵のたびにデバイスが更新される。
- 追加したもの:
  - `KeyMux.Core`: `DeviceLayout`（Jis / Us / Ignore）、`DeviceKey`（デバイスパス → `vid_xxxx&pid_xxxx`）、`UsJisMap`（US スキャン → JIS 配列での `(VK, スキャン, シフト)`）、`DeviceAssignmentStore`（`devices.json`）。
  - `KeyMux.Windows`: `RawInputSource`（RIDEV_INPUTSINK の登録・デバイス列挙・WM_INPUT の解釈）、`RawInputWindow`（WM_INPUT を受け取る不可視ウィンドウ）、`RemapEngine`（LL フック + 最後のデバイス判定 + SendInput 注入、`dwExtraInfo = 0x4B4D0002`）。
  - `KeyMux.Tray`: `SettingsForm`（接続中のキーボードを `vid_xxxx&pid_xxxx` で並べ、JIS / US / 無視 を選ぶ）、`TrayContext` に「キーボードの割り当て...」を追加。
  - `tests/KeyMux.Windows.Tests`: 実機のフック経路の自己テスト。
- `KeyMux.Windows.csproj` に `UseWindowsForms` を追加（`NativeWindow` を使うため）。
- 検証: ビルド 0 警告 0 エラー。`tests/KeyMux.Tests` 64 件パス（`UsJisMap` / `DeviceKey` / `DeviceAssignmentStore` を追加）。`tests/KeyMux.Windows.Tests` 4 件パス（US の `=` `]` `[` `\` が US 配列どおりに入る）。`scripts\Publish.ps1` 成功。
- 実機の手動確認は未実施。`devices.json` に US=`vid_352d&pid_2380`、JIS=`vid_046d&pid_c534` を入れた状態でトレイを起動済み。

### E009 半角/全角の不具合修正と「元の設定に戻す」の撤去（2026-12-15）

- 実機確認で US の記号は US 配列どおりに入ったが、半角/全角だけ `` ` `` になった。原因は 2 つ。
  - フック時点では同じキーの `WM_INPUT` がまだ届いていない（`probe-hook-queue.ps1`: keydown のフック時は PeekMessage で 0 件、keyup 時は 1 件）。「最後に打鍵したデバイス」で即断すると、キーボードを持ち替えた直後の 1 打鍵を必ず前の割り当てで判断する。半角/全角（scan 0x29, vk 0x19）は US の `` ` `` と同じスキャンで、区別できるのはデバイスだけ。
  - `MenuKeyHook` の注入（`dwExtraInfo = 0x4B4D0001`）を `RemapEngine` が自分の注入と見なさず再処理していた。
- 直し方: `RemapEngine` は `MenuKeyHook.InjectTag` も素通しする。判定は keydown を飲み込んで保留し、keyup を素通しして届く `WM_INPUT` でデバイスを確定してから注入する（`probe-swallow-downonly.ps1` で keyup の WM_INPUT が届くことを確認）。保留は keydown の順に並べ、250ms 来なければ元のキーとして送り直す。Ctrl/Alt/Win 同時押しは触らない。
- 自己テスト 6 件パス（JIS の半角/全角が `` ` `` にならない、タグ 0x4B4D0001 の注入を再処理しない、を追加）。
- 「元の設定に戻す」の調査: 最新バックアップ `backup-20261215-105742.json` と現在のレジストリが完全一致（Preload 1=00000411、Substitutes 空、Toggle 1/1/2）で、押しても差分ゼロ。さらに `SwitchTo` はトレイから呼ばれていないのでバックアップは二度と作られず、`LatestPath()` は最新（Layout Hotkey=2、元は 3）を選ぶ作りだった。B案はレジストリを触らないため出番がない。
- 対応: トレイメニューから「元の設定に戻す」を撤去（`TrayContext` の項目と `Restore()` メソッドを削除）。ビルド 0 警告 0 エラー、テスト 64 件パス、publish 成功。

### E010 復元機能の撤去（2026-12-15）

- ユーザー指示「ええやん、消してー」。
- `LayoutSwitcher.Restore()` と `LayoutRegistry.Restore(RegistryState)` を削除。
- 復元専用だった `BackupStore.Load(string)` と `BackupStore.LatestPath()` も削除（`Save` は A案の `SwitchTo` が使うので残す）。
- ビルド 0 警告 0 エラー、`tests/KeyMux.Tests` 64 件パス、publish 成功、トレイ起動確認（pid 40488）。
- README の「安全側の設計」を B案の現状に合わせて更新（keydown 飲み込み + keyup の WM_INPUT で確定、Ctrl/Alt/Win は触らない）。

### E011 メニューキーを修飾キーにしたコード割り当て（2026-12-15）

- ユーザー要望: e 元素のキーボードに無い 音量 / 再生 / 矢印 をメニューキー + 文字キーで出す。
  - menu+Tab ミュート / menu+Q ダウン / menu+W アップ
  - menu+E 戻る / menu+R 再生・一時停止 / menu+T 次
  - menu+J 左 / menu+K 下 / menu+L 右 / menu+I 上
- プローブ `scripts/probes/probe-menu-modifier.ps1` で確認。物理キーを4回待ったが `0x5D` が一度も来ず、
  自己テスト（`VK_APPS` と `Q` を注入）で `menu+q` → `VK_VOLUME_DOWN`、音量 0.126 → 0.100 を確認。
  LL フックで `VK_APPS` を飲み込んで押している間を覚えておけば、コードを判定して注入できる。
- `KeyMux.Core.MenuChordMap` を追加（VK → 出力 VK / スキャン / 拡張キー）。
- `MenuKeyHook` を拡張:
  - メニューキーは down を飲み込み、`_menuDown` を立てる。
  - メニューを押している間に対応キーが down したらコードを注入（`_chordFired` を立てる）。
  - メニューを離したとき、コードを出していなければ半角/全角（`VK_KANJI`）を注入。
  - メディア / 矢印は拡張キー（`KEYEVENTF_EXTENDEDKEY`）で送る。
  - 半角/全角の注入が「離したとき」になったので、押した瞬間には出ない。
- テスト: `MenuChordMapTests` を追加（86 件パス）。`tests/KeyMux.Windows.Tests` に
  `menu+q lowers the volume` と `menu alone inserts no text` を追加（8 件パス）。
- ビルド 0 警告 0 エラー、publish 成功、トレイ起動確認（pid 3088）。

### E012 実機確認: メニューキーのコード割り当てが反応しない（2026-12-15）

- ユーザーが実機（e 元素のキーボード）で試した結果: **コード割り当ては反応なし**。menu+Q などが効かない。
- ただし **メニューキー単独の半角/全角は動いている**（ユーザー確認）。フックは生きていて、
  メニューキーの down/up は届いている。コード側の判定だけが成立していない。
- 自己テスト（注入）では `menu+q` → 音量 0.100 → 0.080 が通っている。実機の打鍵でだけ外れる。
- 明日の調査候補:
  - 実機の打鍵で `_menuDown` と Q の keydown がどの順で来ているか（フックのログを取る）。
  - メニューキーが副コレクション（`MI_01&Col01`）から来る場合の挙動（実測では `vk=0x5D scan=0x5D flags=0x1`）。
  - メニューキー押しっぱなしのリピートで `_chordFired` が戻っていないか。
  - `MenuKeyHook` と `RemapEngine` のフック順序（後から入れた方が先に呼ばれる）。
- トレイは pid 52112 で起動したまま。今日の作業はここまで。

### E013 メニューキーのコード割り当てが実機で反応しない原因の確定（2026-12-16）

- ユーザー確認: メニューキー単独の半角/全角は動く。コード割り当て（menu+Q など）は反応しない。
- ログ（`KEYMUX_MENU_LOG`）で確定:
  - e元素 CK611 はメニューキー押下中、APPS のリピート（30ms 間隔）だけが届き、他のキーは一度も届かない。
  - ロジクールのキーボードでは Q が届き、CHORD が発火する（`10:53:26.886 CHORD vk=0x51 -> 0xAE`）。
  - つまり e元素 はメニューキーが Fn2（発光制御）を兼ねており、押下中はキーボード側で他のキーを吸っている。ソフトからは回避できない。
- 併せて `MenuKeyHook` のリピートバグを修正: 長押しリピートで `_chordFired` が false に戻っていた（`_menuDown` が既に true なら状態を戻さない）。
- ユーザー指示: メニューキー押下中に他のキーが押されたら、その押下は修飾キーとして使ったとみなし、半角/全角は出さない（コード表にないキーでも同じ）。

### E014 Alt をデバイス限定の修飾キーにする（2026-12-16）

- ユーザー要望: Alt を修飾キーにしたいが、他アプリと競合する。特定のキーボードだけで使えないか。
- プローブ `probe-alt-modifier.ps1` で確認:
  - LL フックは Alt を `0xA5`（右 Alt）で見る。素通しなので Alt+Tab は効く。
  - RawInput は Alt を `vk=0x12 scan=0x38` で報告し、`dev=vid_352d&pid_2380`（e元素）と分かる。
  - `CHORD alt+q -> VOLUME_DOWN` が発火（altDowns=6 chords=2）。
- 実装:
  - `RemapEngine` は Alt を飲み込まず、RawInput で Alt を押したデバイスを追跡。そのデバイスが US 割り当てのときだけコードのキーを飲み込む。
  - `MenuChordMap.TryGetForAlt` は Tab を除外（Alt+Tab を残す）。
  - 飲み込んだコードのキーは keyup も飲み込む（`_altSwallowed`）。
  - `ProfileDocument.AltAsModifier` とトレイメニュー「Alt を修飾キーにする」を追加（既定オフ）。
- テスト: `KeyMux.Tests` 92 件パス、`KeyMux.Windows.Tests` 11 件パス（`alt+q lowers the volume`、`alt+Tab is not remapped`）。

### E015 PC 起動時の自動立ち上がり（2026-12-16）

- ユーザー要望: PC 起動時の自動立ち上がりを On/Off するメニューと機能。
- `StartupRegistration` を追加: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` の `KeyMux` 値を読み書き。管理者権限は要らない。登録値は今の実行ファイルのパス（引用符付き）。
- トレイメニューに「PC 起動時に自動で立ち上げる」を追加。開くたびに登録状態をチェックで表示。
- テスト: `StartupRegistration` の登録/解除/トグルを追加（テスト後に元の状態へ戻す）。`KeyMux.Windows.Tests` 17 件パス。

### E016 README と MIT ライセンス（2026-12-16）

- ユーザー指示: README 作成、ライセンスは MIT、作者名 Honobono、子作者 Perch AI Terminal。
- README を現状に合わせて全面書き直し（修飾キー割り当て、Alt の注意、Fn2 制約、スタートアップ、トレイメニュー表、仕組み）。
- `LICENSE`: MIT License、`Copyright (c) 2026 Honobono`。
- 「子作者」は法的な著作権者ではないため LICENSE の copyright 行には入れず、README に「開発支援: Perch AI Terminal（AI-assisted）」として記載。
- コミット: `11b0327`（feat: 修飾キー割り当てとスタートアップ）、`b2dc5c3`（docs: README と MIT ライセンス）。

### E017 完了処理（2026-12-16）

- plan の TODO を更新し、walkthrough を作成、history を編纂、`archive` へ退避する。
