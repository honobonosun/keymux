namespace KeyMux.Core;

/// <summary>変換時にシフト状態をどう扱うか。</summary>
public enum ShiftAdjust
{
    /// <summary>シフト状態はそのまま。</summary>
    None,

    /// <summary>キーの前後でシフトを押す（シフトを離している状態でシフト付き文字を出す）。</summary>
    Press,

    /// <summary>キーの前後でシフトを離す（シフトを押している状態でシフトなし文字を出す）。</summary>
    Release,
}

/// <summary>JIS 配列で目的の文字を出すための注入指示。</summary>
public readonly record struct RemapPlan(ushort Vk, ushort Scan, ShiftAdjust Shift);

/// <summary>
/// US 配列のスキャンコードを、JIS 配列が適用された Windows 上で
/// US 配列どおりの文字にするための変換表。
///
/// 実測（docs/verification-2026-12-15.md §4）で、US キーボードの打鍵は
/// JIS 配列で解釈される。ここでは US 配列のスキャンコード → 目的の文字を求め、
/// その文字を JIS 配列で出す (VK, スキャン, シフト) に読み替える。
/// </summary>
public static class UsJisMap
{
    // US 配列のスキャンコード → (シフトなし, シフトあり)。JIS と結果が違うキーだけを載せる。
    private static readonly Dictionary<ushort, (char Unshifted, char Shifted)> UsKeys = new()
    {
        [0x03] = ('2', '@'),
        [0x07] = ('6', '^'),
        [0x08] = ('7', '&'),
        [0x09] = ('8', '*'),
        [0x0A] = ('9', '('),
        [0x0B] = ('0', ')'),
        [0x0C] = ('-', '_'),
        [0x0D] = ('=', '+'),
        [0x1A] = ('[', '{'),
        [0x1B] = (']', '}'),
        [0x27] = (';', ':'),
        [0x28] = ('\'', '"'),
        [0x29] = ('`', '~'),
        [0x2B] = ('\\', '|'),
    };

    // JIS 配列でその文字を出す (VK, スキャン, シフト)。実測値（同 §4）。
    private static readonly Dictionary<char, (ushort Vk, ushort Scan, bool Shift)> JisKeys = new()
    {
        ['1'] = (0x31, 0x02, false),
        ['!'] = (0x31, 0x02, true),
        ['2'] = (0x32, 0x03, false),
        ['"'] = (0x32, 0x03, true),
        ['3'] = (0x33, 0x04, false),
        ['#'] = (0x33, 0x04, true),
        ['4'] = (0x34, 0x05, false),
        ['$'] = (0x34, 0x05, true),
        ['5'] = (0x35, 0x06, false),
        ['%'] = (0x35, 0x06, true),
        ['6'] = (0x36, 0x07, false),
        ['&'] = (0x36, 0x07, true),
        ['7'] = (0x37, 0x08, false),
        ['\''] = (0x37, 0x08, true),
        ['8'] = (0x38, 0x09, false),
        ['('] = (0x38, 0x09, true),
        ['9'] = (0x39, 0x0A, false),
        [')'] = (0x39, 0x0A, true),
        ['0'] = (0x30, 0x0B, false),
        ['-'] = (0xBD, 0x0C, false),
        ['='] = (0xBD, 0x0C, true),
        ['^'] = (0xDE, 0x0D, false),
        ['~'] = (0xDE, 0x0D, true),
        ['@'] = (0xC0, 0x1A, false),
        ['`'] = (0xC0, 0x1A, true),
        ['['] = (0xDB, 0x1B, false),
        ['{'] = (0xDB, 0x1B, true),
        [';'] = (0xBB, 0x27, false),
        ['+'] = (0xBB, 0x27, true),
        [':'] = (0xBA, 0x28, false),
        ['*'] = (0xBA, 0x28, true),
        [']'] = (0xDD, 0x2B, false),
        ['}'] = (0xDD, 0x2B, true),
        [','] = (0xBC, 0x33, false),
        ['<'] = (0xBC, 0x33, true),
        ['.'] = (0xBE, 0x34, false),
        ['>'] = (0xBE, 0x34, true),
        ['/'] = (0xBF, 0x35, false),
        ['?'] = (0xBF, 0x35, true),
        ['\\'] = (0xE2, 0x73, false),
        ['_'] = (0xE2, 0x73, true),
        ['|'] = (0xDC, 0x7D, true),
    };

    /// <summary>このスキャンコードは US 側で変換対象になりうるか。</summary>
    public static bool IsRemapCandidate(ushort scan) => UsKeys.ContainsKey(scan);

    /// <summary>
    /// US 配列のスキャンコードとシフト状態から、JIS 配列で同じ文字を出す注入指示を返す。
    /// 変換不要（JIS でも同じ結果）なら null。
    /// </summary>
    public static RemapPlan? Map(ushort usScan, bool shiftHeld)
    {
        if (!UsKeys.TryGetValue(usScan, out var chars))
            return null;

        var want = shiftHeld ? chars.Shifted : chars.Unshifted;
        if (!JisKeys.TryGetValue(want, out var target))
            return null;

        // 同じキー・同じシフト状態で出せるなら、そのまま流せばよい。
        if (target.Scan == usScan && target.Shift == shiftHeld)
            return null;

        if (target.Shift == shiftHeld)
            return new RemapPlan(target.Vk, target.Scan, ShiftAdjust.None);

        return new RemapPlan(target.Vk, target.Scan, shiftHeld ? ShiftAdjust.Release : ShiftAdjust.Press);
    }
}
