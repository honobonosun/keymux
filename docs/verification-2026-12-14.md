# 実機検証 2026-12-14 — 配列はデバイス単位で縛れるか

対象機: Windows / .NET 10.0.405 / キーボード 1 台接続(ロジクール VID_046D PID_C534)

## 結論

**Windows の標準機構に「物理キーボードごとに配列を割り当てる」仕組みは存在しない。**
配列はユーザー単位(`HKCU`)で、フォアグラウンドのスレッドに適用される。デバイスとは結び付いていない。

したがって「このキーボードは US、あれは JIS」をレジストリだけで実現することはできない。
KeyMux の設計はここで分岐する。

## 確認した事実

### 1. 配列の実体はユーザー単位

```
HKCU\Keyboard Layout\Preload
    1 = 00000411        (JIS のみ)
HKCU\Keyboard Layout\Substitutes
    (キーは存在するが空)
HKCU\Keyboard Layout\Toggle
    Language Hotkey = 1 / Hotkey = 1 / Layout Hotkey = 3
```

`GetKeyboardLayoutList` も `04110411` の 1 本のみ。`GetKeyboardLayout(0)` も `04110411`。

### 2. デバイス側に配列を持たせるキーは無い

`HKLM\SYSTEM\CurrentControlSet\Enum\HID\*\*\Device Parameters` を全走査したが、
配列に関係する値は存在しなかった。キーボード系インスタンスに出るのは以下だけ。

- `Kbd2Device` — Razer Synapse が入れるドライバフラグ。配列とは無関係。
- `FlipFlopWheel` などの HID パラメータ — マウス・スクロール系。

`HKLM\SYSTEM\CurrentControlSet\Control\Keyboard Layout` にあるのは `DosKeybCodes` / `DosKeybIDs` のみで、
`Scancode Map` は未設定。これはマシン全体のスキャンコード差し替えで、デバイス単位ではない。

`kbdclass` / `kbdhid` の `Parameters` にも配列関連の値は無い。

### 3. レイザーの残骸は「幽霊デバイス」

`Get-PnpDevice -Class Keyboard` の全件:

| デバイス | Present | 備考 |
|---|---|---|
| HID\VID_046D&PID_C534 (ロジクール) | **OK / True** | 現在接続中の 1 台 |
| HID\VID_1532&PID_0257 (Razer Huntsman Mini) | False | 過去の接続記録 |
| HID\VID_1532&PID_009A | False | 過去の接続記録 |
| HID\VID_05A4&PID_3002 | False | 過去の接続記録 |
| HID\VID_28BD&PID_080A | False | ペンタブ系 |
| HID\VID_0A12&PID_4007 | False | Bluetooth |

レイザーは `oem199.inf` / `oem200.inf` / `oem190.inf` を残しているが、いずれも `Present: False`。
配列設定には一切影響していない。US 配列の痕跡は `HKCU\Keyboard Layout` 配下にも
`HKCU\Software\Microsoft\CTF\Assemblies` にも無い(前者は `0x00000411` のみ)。

### 4. ランタイムでの配列追加は可能(ただしプロセスを越えない)

`LoadKeyboardLayout("00000409", KLF_ACTIVATE | KLF_NOTELLSHELL)` で
`GetKeyboardLayoutList` に `04090409` が現れ、そのプロセスの現在配列も切り替わった。
`UnloadKeyboardLayout` で除去でき、元の `04110411` 単独に戻ることを確認済み。

つまり **プロセス内での切り替えは軽い**。ただしこれはそのプロセスのスレッドにしか効かない。
他プロセス(エクスプローラー、エディタ等)の配列は変わらない。

## 設計への影響

「同時利用」の意味が 2 通りに割れる。ここが分岐点。

### A. 複数配列を同時に有効化し、トレイで切り替える

- `Preload` に N 本並べる + `Substitutes` で差し替え。
- トレイから選ぶと全キーボード共通で配列が変わる。
- **レジストリだけで完結する。** 実装は小さく、危険も少ない。
- 制約: 物理キーボードごとの割り当てはできない。「今 US を使いたい」の切り替えになる。

### B. 物理キーボードごとに配列を固定する

- レジストリでは不可能。入力経路に割り込む必要がある。
- 現実的な手段は 2 つ:
  - **RawInput + SendInput のリマップ層** — どのデバイスから来た入力を RawInput で判別し、
    スキャンコードを変換して送出。ドライバ署名不要。ただし遅延と IME の相性に難あり。
  - **キーボードフィルタドライバ** — 正攻法だが署名と配布の敷居が高い。トレイツールの範囲を超える。
- 実装量は A の数倍。IME(日本語入力)との相互作用が最大のリスク。

## 未検証

- 2 台目の物理キーボードを接続した状態での挙動。ただし上記のとおりデバイス別キーが
  存在しないため、両方が同じ配列になることは構造上ほぼ確定。実測での確認は未実施。
- RawInput 経由でデバイスを判別したときの、スキャンコード変換の実装コストと遅延。
