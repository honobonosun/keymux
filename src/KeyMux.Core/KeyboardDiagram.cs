namespace KeyMux.Core;

/// <summary>
/// キーボード図面の 1 キー。物理位置（スキャンコード）で並べ、刻印だけを US / JIS で切り替える。
/// </summary>
/// <param name="ScanCode">スキャンコード（set 1 の make code）。スペーサーは 0。</param>
/// <param name="Extended">拡張キー（E0 付き）か。</param>
/// <param name="Width">幅（1 = 標準キー 1 個分）。</param>
/// <param name="WidthJis">JIS 表示のときの幅。null なら Width を使う。</param>
/// <param name="LabelUs">US 表示の刻印。</param>
/// <param name="LabelJis">JIS 表示の刻印。</param>
/// <param name="JisOnly">JIS 表示のときだけ出すキー（ろ など）。</param>
/// <param name="IsSpacer">何も描かない隙間。</param>
public sealed record DiagramKey(
    ushort ScanCode,
    bool Extended,
    double Width,
    string LabelUs,
    string LabelJis,
    double? WidthJis = null,
    bool JisOnly = false,
    bool IsSpacer = false)
{
    public double WidthFor(bool jis) => jis ? WidthJis ?? Width : Width;
    public string LabelFor(bool jis) => jis ? LabelJis : LabelUs;
}

/// <summary>
/// キーボード図面のキー定義。標準的な 60%〜フルサイズの文字キー・修飾キー・矢印を描く。
/// テンキー・メディアキー・ノート PC の特殊キーは対象外。
/// </summary>
public static class KeyboardDiagram
{
    private static DiagramKey Spacer(double width) =>
        new(0, false, width, "", "", IsSpacer: true);

    private static DiagramKey K(ushort scan, string us, string jis, double width = 1.0) =>
        new(scan, false, width, us, jis);

    private static DiagramKey K(ushort scan, string label, double width = 1.0) =>
        new(scan, false, width, label, label);

    private static DiagramKey E(ushort scan, string label, double width = 1.0) =>
        new(scan, true, width, label, label);

    /// <summary>図面の行。各行の幅の合計は 15 になる。</summary>
    public static IReadOnlyList<IReadOnlyList<DiagramKey>> Rows { get; } = new[]
    {
        // 数字段
        new[]
        {
            K(0x29, "~\n`", "半角/全角"),
            K(0x02, "!\n1"),
            K(0x03, "@\n2", "\"\n2"),
            K(0x04, "#\n3"),
            K(0x05, "$\n4"),
            K(0x06, "%\n5"),
            K(0x07, "^\n6", "&\n6"),
            K(0x08, "&\n7", "'\n7"),
            K(0x09, "*\n8", "(\n8"),
            K(0x0A, "(\n9", ")\n9"),
            K(0x0B, ")\n0", "0"),
            K(0x0C, "_\n-", "=\n-"),
            K(0x0D, "+\n=", "~\n^"),
            K(0x0E, "Backspace", 2.0),
        },
        // QWERTY 段
        new[]
        {
            K(0x0F, "Tab", 1.5),
            K(0x10, "Q"), K(0x11, "W"), K(0x12, "E"), K(0x13, "R"), K(0x14, "T"),
            K(0x15, "Y"), K(0x16, "U"), K(0x17, "I"), K(0x18, "O"), K(0x19, "P"),
            K(0x1A, "{\n[", "`\n@"),
            K(0x1B, "}\n]", "{\n["),
            K(0x2B, "|\n\\", "}\n]", 1.5),
        },
        // ASDF 段
        new[]
        {
            K(0x3A, "Caps", 1.75),
            K(0x1E, "A"), K(0x1F, "S"), K(0x20, "D"), K(0x21, "F"), K(0x22, "G"),
            K(0x23, "H"), K(0x24, "J"), K(0x25, "K"), K(0x26, "L"),
            K(0x27, ":\n;", "+\n;"),
            K(0x28, "\"\n'", "*\n:"),
            K(0x1C, "Enter", 2.25),
        },
        // ZXCV 段
        new[]
        {
            K(0x2A, "Shift", 2.25),
            K(0x2C, "Z"), K(0x2D, "X"), K(0x2E, "C"), K(0x2F, "V"), K(0x30, "B"),
            K(0x31, "N"), K(0x32, "M"),
            K(0x33, "<\n,"), K(0x34, ">\n."), K(0x35, "?\n/"),
            new DiagramKey(0x73, false, 1.0, "\\\nろ", "\\\nろ", JisOnly: true),
            new DiagramKey(0x36, false, 2.75, "Shift", "Shift", WidthJis: 1.75),
        },
        // 最下段
        new[]
        {
            K(0x1D, "Ctrl", 1.25),
            E(0x5B, "Win", 1.25),
            K(0x38, "Alt", 1.25),
            K(0x39, "", 6.25),
            E(0x38, "Alt", 1.25),
            E(0x5C, "Win", 1.25),
            E(0x5D, "Menu", 1.25),
            E(0x1D, "Ctrl", 1.25),
        },
        // 矢印（上）
        new[]
        {
            Spacer(11.0),
            E(0x48, "↑"),
            Spacer(3.0),
        },
        // 矢印（左右下）
        new[]
        {
            Spacer(10.0),
            E(0x4B, "←"),
            E(0x50, "↓"),
            E(0x4D, "→"),
            Spacer(2.0),
        },
    };

    /// <summary>スキャンコードと拡張フラグから図面のキーを引く。無ければ null。</summary>
    public static DiagramKey? Find(ushort scanCode, bool extended)
    {
        foreach (var row in Rows)
        {
            foreach (var key in row)
            {
                if (!key.IsSpacer && key.ScanCode == scanCode && key.Extended == extended)
                    return key;
            }
        }

        return null;
    }
}
