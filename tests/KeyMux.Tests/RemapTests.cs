using KeyMux.Core;

namespace KeyMux.Tests;

static class UsJisMapTests
{
    public static void Run()
    {
        Console.WriteLine("UsJisMap");

        // 変換対象: US の = は JIS では ^ になるので、JIS の = (0xBD, shift) に読み替える。
        var eq = UsJisMap.Map(0x0D, shiftHeld: false);
        Program.Check(eq is not null, "US '=' is remapped");
        Program.CheckEqual((ushort)0xBD, eq!.Value.Vk, "US '=' maps to JIS '=' VK");
        Program.CheckEqual(ShiftAdjust.Press, eq.Value.Shift, "US '=' needs shift press");

        // シフト付きの = は + なので、JIS の + (0xBB, shift) になる。
        var plus = UsJisMap.Map(0x0D, shiftHeld: true);
        Program.Check(plus is not null, "US '+' is remapped");
        Program.CheckEqual((ushort)0xBB, plus!.Value.Vk, "US '+' maps to JIS '+' VK");
        Program.CheckEqual(ShiftAdjust.None, plus.Value.Shift, "US '+' keeps shift");

        // US の ] は JIS の ] (0xDD) に。
        var rb = UsJisMap.Map(0x1B, shiftHeld: false);
        Program.Check(rb is not null, "US ']' is remapped");
        Program.CheckEqual((ushort)0xDD, rb!.Value.Vk, "US ']' maps to JIS ']' VK");

        // US の [ (0x1A) は JIS の [ (0xDB) に。
        var lb = UsJisMap.Map(0x1A, shiftHeld: false);
        Program.Check(lb is not null, "US '[' is remapped");
        Program.CheckEqual((ushort)0xDB, lb!.Value.Vk, "US '[' maps to JIS '[' VK");
        Program.CheckEqual(ShiftAdjust.None, lb.Value.Shift, "US '[' keeps shift");

        // US の ` (0x29) は JIS の @ (0xC0) に。JIS ではシフト付きなので Press。
        var grave = UsJisMap.Map(0x29, shiftHeld: false);
        Program.Check(grave is not null, "US '`' is remapped");
        Program.CheckEqual((ushort)0xC0, grave!.Value.Vk, "US '`' maps to JIS '@' VK");
        Program.CheckEqual(ShiftAdjust.Press, grave.Value.Shift, "US '`' needs shift press on JIS");

        // US の \ は JIS の ¥ (0xE2) に。
        var backslash = UsJisMap.Map(0x2B, shiftHeld: false);
        Program.Check(backslash is not null, "US '\\' is remapped");
        Program.CheckEqual((ushort)0xE2, backslash!.Value.Vk, "US '\\' maps to JIS yen VK");

        // 英字は変換対象外。
        Program.Check(!UsJisMap.IsRemapCandidate(0x1E), "letter 'a' is not a remap candidate");
        Program.Check(UsJisMap.Map(0x1E, false) is null, "letter 'a' yields no plan");

        // シフト付き US 2 は @。JIS の @ はシフトなしなので Release。
        var at = UsJisMap.Map(0x03, shiftHeld: true);
        Program.Check(at is not null, "US shift+2 is remapped");
        Program.CheckEqual((ushort)0xC0, at!.Value.Vk, "US shift+2 maps to JIS '@' VK");
        Program.CheckEqual(ShiftAdjust.Release, at.Value.Shift, "US shift+2 needs shift release on JIS");

        // JIS と結果が同じキーは null（素通し）。
        Program.Check(UsJisMap.Map(0x27, shiftHeld: false) is null, "US ';' passes through (same on JIS)");
        Program.Check(UsJisMap.Map(0x27, shiftHeld: true) is not null, "US ':' is remapped");
    }
}

static class DeviceKeyTests
{
    public static void Run()
    {
        Console.WriteLine("DeviceKey");

        var us = DeviceKey.FromPath(
            @"\\?\hid#vid_352d&pid_2380&mi_01&col01#9&2605a0e1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}\kbd");
        Program.CheckEqual("vid_352d&pid_2380", us, "US keyboard key from path");

        var jis = DeviceKey.FromPath(
            @"\\?\hid#vid_046d&pid_c534&mi_00#9&dda1e13&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}\kbd");
        Program.CheckEqual("vid_046d&pid_c534", jis, "JIS keyboard key from path");

        // 同じキーボードの別コレクションは同じキーになる。
        var usSub = DeviceKey.FromPath(
            @"\\?\hid#vid_352d&pid_2380&mi_01&col05#9&2605a0e1&0&0004#{4d1e55b2-f16f-11cf-88cb-001111000030}");
        Program.CheckEqual(us, usSub, "sub-collection shares the same key");

        Program.Check(DeviceKey.FromPath(null) is null, "null path yields null");
        Program.Check(DeviceKey.FromPath(@"\\?\hid#pentablet&col01#1&2d595ca7&1&0000#...") is null, "non-VID/PID path yields null");
    }
}

static class DeviceAssignmentStoreTests
{
    public static void Run()
    {
        Console.WriteLine("DeviceAssignmentStore");

        var dir = Path.Combine(Path.GetTempPath(), "keymux-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new DeviceAssignmentStore(Path.Combine(dir, "devices.json"));

            Program.CheckEqual(0, store.Load().Count, "missing file yields empty list");

            var list = new[]
            {
                new DeviceAssignment("vid_352d&pid_2380", DeviceLayout.Us),
                new DeviceAssignment("vid_046d&pid_c534", DeviceLayout.Jis),
            };
            store.Save(list);

            var back = store.Load();
            Program.CheckEqual(2, back.Count, "round trip keeps count");
            Program.CheckEqual(DeviceLayout.Us, back[0].Layout, "round trip keeps US layout");
            Program.CheckEqual("vid_352d&pid_2380", back[0].DeviceKey, "round trip keeps device key");
            Program.CheckEqual(DeviceLayout.Jis, back[1].Layout, "round trip keeps JIS layout");

            // エイリアスの往復
            store.Save(new[]
            {
                new DeviceAssignment("vid_352d&pid_2380", DeviceLayout.Us, "e元素"),
            });
            var withAlias = store.Load();
            Program.CheckEqual("e元素", withAlias[0].Alias, "alias round trip");
            Program.CheckEqual("e元素", withAlias[0].DisplayName, "display name uses alias");
            Program.CheckEqual(2, withAlias.Count, "merge save keeps the other device");

            // 空文字のエイリアスは未設定に正規化される
            store.Save(new[]
            {
                new DeviceAssignment("vid_352d&pid_2380", DeviceLayout.Us, "   "),
            });
            var cleared = store.Load().First(a => a.DeviceKey == "vid_352d&pid_2380");
            Program.Check(cleared.Alias is null, "blank alias is normalized to null");
            Program.CheckEqual("vid_352d&pid_2380", cleared.DisplayName, "display name falls back to device key");

            // alias の無い旧形式が読める
            File.WriteAllText(
                Path.Combine(dir, "devices.json"),
                "[{\"deviceKey\":\"vid_046d&pid_c534\",\"layout\":\"jis\"}]");
            var legacy = store.Load();
            Program.CheckEqual(1, legacy.Count, "legacy json without alias loads");
            Program.Check(legacy[0].Alias is null, "legacy json has null alias");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static class KeyboardDiagramTests
{
    public static void Run()
    {
        Console.WriteLine("KeyboardDiagram");

        var at = KeyboardDiagram.Find(0x03, false);
        Program.Check(at is not null, "digit 2 is on the diagram");
        Program.CheckEqual("@\n2", at!.LabelFor(false), "US label for digit 2");
        Program.CheckEqual("\"\n2", at.LabelFor(true), "JIS label for digit 2");

        var bracket = KeyboardDiagram.Find(0x1A, false);
        Program.Check(bracket is not null, "0x1A is on the diagram");
        Program.CheckEqual("{\n[", bracket!.LabelFor(false), "US label for 0x1A");
        Program.CheckEqual("`\n@", bracket.LabelFor(true), "JIS label for 0x1A");

        // 拡張キーは別のキーとして引ける
        var up = KeyboardDiagram.Find(0x48, true);
        Program.Check(up is not null, "extended up arrow is on the diagram");
        Program.Check(KeyboardDiagram.Find(0x48, false) is null, "non-extended 0x48 is not the up arrow");

        // JIS だけのキー
        var ro = KeyboardDiagram.Find(0x73, false);
        Program.Check(ro is not null && ro.JisOnly, "0x73 is a JIS-only key");

        // 各行の幅は 15
        foreach (var row in KeyboardDiagram.Rows)
        {
            double us = row.Where(k => !k.JisOnly).Sum(k => k.WidthFor(false));
            double jis = row.Sum(k => k.WidthFor(true));
            Program.Check(Math.Abs(us - 15.0) < 0.01, $"row width is 15 (US: {us})");
            Program.Check(Math.Abs(jis - 15.0) < 0.01, $"row width is 15 (JIS: {jis})");
        }
    }
}

static class MenuChordMapTests
{
    public static void Run()
    {
        Console.WriteLine("MenuChordMap");

        // 音量: Tab ミュート / Q ダウン / W アップ
        Program.Check(MenuChordMap.TryGet(0x09, out var mute), "menu+Tab is a chord");
        Program.CheckEqual((ushort)0xAD, mute.Vk, "menu+Tab is VK_VOLUME_MUTE");
        Program.Check(MenuChordMap.TryGet(0x51, out var down), "menu+Q is a chord");
        Program.CheckEqual((ushort)0xAE, down.Vk, "menu+Q is VK_VOLUME_DOWN");
        Program.Check(MenuChordMap.TryGet(0x57, out var up), "menu+W is a chord");
        Program.CheckEqual((ushort)0xAF, up.Vk, "menu+W is VK_VOLUME_UP");

        // 再生: E 戻る / R 再生・一時停止 / T 次
        Program.Check(MenuChordMap.TryGet(0x45, out var prev), "menu+E is a chord");
        Program.CheckEqual((ushort)0xB1, prev.Vk, "menu+E is VK_MEDIA_PREV_TRACK");
        Program.Check(MenuChordMap.TryGet(0x52, out var play), "menu+R is a chord");
        Program.CheckEqual((ushort)0xB3, play.Vk, "menu+R is VK_MEDIA_PLAY_PAUSE");
        Program.Check(MenuChordMap.TryGet(0x54, out var next), "menu+T is a chord");
        Program.CheckEqual((ushort)0xB0, next.Vk, "menu+T is VK_MEDIA_NEXT_TRACK");

        // 矢印: J 左 / K 下 / L 右 / I 上
        Program.Check(MenuChordMap.TryGet(0x4A, out var left), "menu+J is a chord");
        Program.CheckEqual((ushort)0x25, left.Vk, "menu+J is VK_LEFT");
        Program.Check(MenuChordMap.TryGet(0x4B, out var downArrow), "menu+K is a chord");
        Program.CheckEqual((ushort)0x28, downArrow.Vk, "menu+K is VK_DOWN");
        Program.Check(MenuChordMap.TryGet(0x4C, out var right), "menu+L is a chord");
        Program.CheckEqual((ushort)0x27, right.Vk, "menu+L is VK_RIGHT");
        Program.Check(MenuChordMap.TryGet(0x49, out var upArrow), "menu+I is a chord");
        Program.CheckEqual((ushort)0x26, upArrow.Vk, "menu+I is VK_UP");

        // 割り当ての無いキーはコードではない。
        Program.Check(!MenuChordMap.IsChordKey(0x41), "letter 'A' is not a chord key");
        Program.Check(!MenuChordMap.TryGet(0x41, out _), "letter 'A' yields no chord");

        // Alt のコード表は Tab を含めない（Alt+Tab を壊さない）。
        Program.Check(!MenuChordMap.TryGetForAlt(0x09, out _), "alt+Tab is not a chord (Alt+Tab stays)");
        Program.Check(MenuChordMap.TryGetForAlt(0x51, out var altDown), "alt+Q is a chord");
        Program.CheckEqual((ushort)0xAE, altDown.Vk, "alt+Q is VK_VOLUME_DOWN");
        Program.Check(MenuChordMap.TryGetForAlt(0x57, out var altUp), "alt+W is a chord");
        Program.CheckEqual((ushort)0xAF, altUp.Vk, "alt+W is VK_VOLUME_UP");
        Program.Check(!MenuChordMap.TryGetForAlt(0x41, out _), "alt+A yields no chord");
    }
}
