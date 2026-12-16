using KeyMux.Core;

namespace KeyMux.Tests;

/// <summary>
/// 外部パッケージなしのコンソール式アサーションランナー。
/// 1 つでも失敗したら非ゼロで終了する。
/// </summary>
static class Program
{
    private static int _passed;
    private static int _failed;

    static int Main()
    {
        ProfileStoreTests.Run();
        ValidationTests.Run();
        LayoutDiffTests.Run();
        RegistryStateJsonTests.Run();
        UsJisMapTests.Run();
        DeviceKeyTests.Run();
        DeviceAssignmentStoreTests.Run();
        KeyboardDiagramTests.Run();
        MenuChordMapTests.Run();

        Console.WriteLine();
        Console.WriteLine($"passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    public static void Check(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  ok   {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL {name}");
        }
    }

    public static void CheckEqual<T>(T expected, T actual, string name)
    {
        var same = EqualityComparer<T>.Default.Equals(expected, actual);
        Check(same, same ? name : $"{name} (expected={expected}, actual={actual})");
    }

    public static void CheckThrows<TException>(Action action, string name) where TException : Exception
    {
        try
        {
            action();
            Check(false, $"{name} (no exception)");
        }
        catch (TException)
        {
            Check(true, name);
        }
        catch (Exception ex)
        {
            Check(false, $"{name} (wrong exception: {ex.GetType().Name})");
        }
    }
}

static class ProfileStoreTests
{
    public static void Run()
    {
        Console.WriteLine("ProfileStore");

        var dir = Path.Combine(Path.GetTempPath(), "keymux-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "profiles.json");
            var store = new ProfileStore(path);

            var loaded = store.Load();
            Program.CheckEqual(2, loaded.Profiles.Count, "default has 2 profiles when file is missing");

            var doc = new ProfileDocument(
                new[]
                {
                    new KeyboardLayoutProfile("us", "English (US)", "00000409"),
                    new KeyboardLayoutProfile("jis", "日本語 (JIS)", "00000411"),
                },
                new ManagedEntries(new[] { 3 }, new[] { "d0010411" }),
                "us",
                MenuKeyAsKanji: true);

            store.Save(doc);
            var roundTrip = store.Load();
            Program.CheckEqual(2, roundTrip.Profiles.Count, "round trip keeps profile count");
            Program.CheckEqual("us", roundTrip.ActiveProfileId, "round trip keeps active profile");
            Program.CheckEqual(true, roundTrip.MenuKeyAsKanji, "round trip keeps MenuKeyAsKanji toggle");
            Program.CheckEqual(1, roundTrip.Managed.PreloadPositions.Count, "round trip keeps managed preload positions");
            Program.CheckEqual("d0010411", roundTrip.Managed.SubstituteNames[0], "round trip keeps managed substitutes");

            // トグルはプロファイルから独立している: 既定は false、保存値は文書に残る。
            Program.CheckEqual(false, ProfileDocument.Default().MenuKeyAsKanji, "default menu key toggle is off");
            var toggled = doc with { MenuKeyAsKanji = false };
            Program.CheckEqual(false, toggled.MenuKeyAsKanji, "toggle can be turned off independently of profiles");

            File.WriteAllText(path, "{ broken json");
            Program.CheckThrows<System.Text.Json.JsonException>(() => store.Load(), "broken json throws");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static class ValidationTests
{
    public static void Run()
    {
        Console.WriteLine("Validation");

        var ok = new[]
        {
            new KeyboardLayoutProfile("jis", "日本語 (JIS)", "00000411"),
            new KeyboardLayoutProfile("us", "English (US)", "00000409"),
        };
        Program.CheckEqual(0, Validation.Validate(ok).Count, "valid profiles pass");

        Program.Check(Validation.Validate(Array.Empty<KeyboardLayoutProfile>()).Count > 0, "empty list is rejected");

        var emptyId = new[] { new KeyboardLayoutProfile("", "x", "00000409") };
        Program.Check(Validation.Validate(emptyId).Count > 0, "empty Id is rejected");

        var duplicate = new[]
        {
            new KeyboardLayoutProfile("us", "A", "00000409"),
            new KeyboardLayoutProfile("US", "B", "00000409"),
        };
        Program.Check(Validation.Validate(duplicate).Count > 0, "duplicate Id is rejected");

        var badLayout = new[] { new KeyboardLayoutProfile("us", "A", "409") };
        Program.Check(Validation.Validate(badLayout).Count > 0, "short LayoutId is rejected");

        var badSub = new[] { new KeyboardLayoutProfile("us", "A", "00000409", SubstituteId: "zzzz") };
        Program.Check(Validation.Validate(badSub).Count > 0, "bad SubstituteId is rejected");
    }
}

static class LayoutDiffTests
{
    private static readonly KeyboardLayoutProfile Jis = new("jis", "日本語 (JIS)", "00000411");
    private static readonly KeyboardLayoutProfile Us = new("us", "English (US)", "00000409");

    public static void Run()
    {
        Console.WriteLine("LayoutDiff");

        // 空の Preload に 2 プロファイルを追加する
        var diff = LayoutDiff.Compute(RegistryState.Empty, new[] { Jis, Us }, ManagedEntries.Empty);
        Program.CheckEqual(2, diff.Ops.Count, "empty preload gets 2 adds");
        Program.Check(diff.Ops.Contains(new PreloadSet(1, "00000411")), "first add at position 1");
        Program.Check(diff.Ops.Contains(new PreloadSet(2, "00000409")), "second add at position 2");
        Program.CheckEqual(2, diff.Managed.PreloadPositions.Count, "managed positions recorded");

        // 既存の連番を保つ
        var current = new RegistryState(
            new Dictionary<int, string> { [1] = "00000411" },
            new Dictionary<string, string>(),
            new Dictionary<string, string>());
        var diff2 = LayoutDiff.Compute(current, new[] { Jis, Us }, ManagedEntries.Empty);
        Program.CheckEqual(1, diff2.Ops.Count, "existing preload is kept");
        Program.Check(diff2.Ops.Contains(new PreloadSet(2, "00000409")), "new entry goes after existing max");

        // 変更が無いときは空の差分
        var noChange = LayoutDiff.Compute(
            new RegistryState(
                new Dictionary<int, string> { [1] = "00000411", [2] = "00000409" },
                new Dictionary<string, string>(),
                new Dictionary<string, string>()),
            new[] { Jis, Us },
            ManagedEntries.Empty);
        Program.Check(noChange.IsEmpty, "no change yields empty diff");

        // ユーザー手動の値を削除しない
        var manual = new RegistryState(
            new Dictionary<int, string> { [1] = "00000411", [2] = "00000409", [3] = "00000407" },
            new Dictionary<string, string>(),
            new Dictionary<string, string>());
        var diff3 = LayoutDiff.Compute(manual, new[] { Jis }, ManagedEntries.Empty);
        Program.Check(diff3.IsEmpty, "user-managed extra preload is not deleted");

        // 自分で追加した不要な値を削除する
        var managed = new ManagedEntries(new[] { 3 }, Array.Empty<string>());
        var diff4 = LayoutDiff.Compute(manual, new[] { Jis }, managed);
        Program.Check(diff4.Ops.Contains(new PreloadDelete(3)), "managed extra preload is deleted");

        // Substitutes の差し替え
        var sub = new KeyboardLayoutProfile("us-alt", "US (alt)", "00000409", SubstituteId: "d0010409");
        var diff5 = LayoutDiff.Compute(RegistryState.Empty, new[] { sub }, ManagedEntries.Empty);
        Program.Check(diff5.Ops.Contains(new SubstituteSet("d0010409", "00000409")), "substitute is set");
        Program.Check(diff5.Ops.Contains(new PreloadSet(1, "d0010409")), "preload uses substitute id");
    }
}

static class RegistryStateJsonTests
{
    public static void Run()
    {
        Console.WriteLine("RegistryState JSON");

        var state = new RegistryState(
            new Dictionary<int, string> { [1] = "00000411", [2] = "00000409" },
            new Dictionary<string, string> { ["d0010411"] = "00000411" },
            new Dictionary<string, string> { ["Hotkey"] = "3" });

        var json = System.Text.Json.JsonSerializer.Serialize(state);
        var back = System.Text.Json.JsonSerializer.Deserialize<RegistryState>(json);

        Program.Check(back is not null, "round trip is not null");
        Program.CheckEqual(2, back!.Preload.Count, "preload count survives");
        Program.CheckEqual("00000409", back.Preload[2], "preload value survives");
        Program.CheckEqual("00000411", back.Substitutes["d0010411"], "substitute survives");
        Program.CheckEqual("3", back.Toggle["Hotkey"], "toggle survives");
    }
}
