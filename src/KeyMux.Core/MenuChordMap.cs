namespace KeyMux.Core;

/// <summary>メニューキーを押しながら打つと出るキー。</summary>
public readonly record struct MenuChordKey(ushort Vk, ushort Scan, bool Extended);

/// <summary>
/// メニューキー（VK_APPS）を修飾キーとして使うときの割り当て。
/// e 元素のキーボードに無い 音量 / 再生 / 矢印 を、メニューキー + 文字キーで出す。
///
/// 実測（docs/verification-2026-12-15.md §9）で、LL フックで VK_APPS を飲み込んで
/// 押している間を覚えておけば、他のキーと組み合わせて VK_VOLUME_DOWN などを
/// 注入できることを確認した。
/// </summary>
public static class MenuChordMap
{
    // メニューキー + この VK → 出力するキー（VK, スキャン, 拡張キーか）。
    private static readonly Dictionary<ushort, MenuChordKey> Map = new()
    {
        [0x09] = new(0xAD, 0x20, true),  // Tab → VK_VOLUME_MUTE
        [0x51] = new(0xAE, 0x2E, true),  // Q   → VK_VOLUME_DOWN
        [0x57] = new(0xAF, 0x30, true),  // W   → VK_VOLUME_UP
        [0x45] = new(0xB1, 0x10, true),  // E   → VK_MEDIA_PREV_TRACK
        [0x52] = new(0xB3, 0x22, true),  // R   → VK_MEDIA_PLAY_PAUSE
        [0x54] = new(0xB0, 0x19, true),  // T   → VK_MEDIA_NEXT_TRACK
        [0x4A] = new(0x25, 0x4B, true),  // J   → VK_LEFT
        [0x4B] = new(0x28, 0x50, true),  // K   → VK_DOWN
        [0x4C] = new(0x27, 0x4D, true),  // L   → VK_RIGHT
        [0x49] = new(0x26, 0x48, true),  // I   → VK_UP
    };

    /// <summary>メニューキーと同時に押されたキーに対応する出力を返す。</summary>
    public static bool TryGet(ushort vk, out MenuChordKey chord) => Map.TryGetValue(vk, out chord);

    /// <summary>
    /// Alt を修飾キーとして使うときの割り当て。Alt+Tab は Windows の常用ショートカットなので
    /// Tab は含めない（Alt+Tab を壊さない）。
    /// </summary>
    public static bool TryGetForAlt(ushort vk, out MenuChordKey chord)
    {
        if (vk == 0x09) // Tab
        {
            chord = default;
            return false;
        }

        return Map.TryGetValue(vk, out chord);
    }

    /// <summary>このキーはメニューキーとの組み合わせを持つか。</summary>
    public static bool IsChordKey(ushort vk) => Map.ContainsKey(vk);
}
