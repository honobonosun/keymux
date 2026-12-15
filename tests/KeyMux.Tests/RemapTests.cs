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
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
