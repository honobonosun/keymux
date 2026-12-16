using KeyMux.Core;
using KeyMux.Tray;
using KeyMux.Windows;

namespace KeyMux.Tray.Tests;

/// <summary>
/// GUI の自己テスト。フォームを実際に作り、コントロールを操作して結果を見る。
/// 外部パッケージなしのコンソール式アサーションランナー。
/// </summary>
static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        PlaceholderTests.Run();
        IdentifierFormTests.Run();
        SettingsFormTests.Run();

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

    /// <summary>一時ディレクトリに devices.json を作る。</summary>
    public static (string Dir, DeviceAssignmentStore Store) TempStore()
    {
        var dir = Path.Combine(Path.GetTempPath(), "keymux-gui-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return (dir, new DeviceAssignmentStore(Path.Combine(dir, "devices.json")));
    }
}

static class PlaceholderTests
{
    public static void Run()
    {
        Console.WriteLine("PlaceholderTextBox");

        using var box = new PlaceholderTextBox("ここにキーワードを入力して試し打ち");

        Program.Check(box.IsShowingPlaceholder, "starts with placeholder");
        Program.CheckEqual("ここにキーワードを入力して試し打ち", box.Text, "placeholder text is shown");
        Program.CheckEqual("", box.Value, "value is empty while placeholder is shown");
        Program.CheckEqual(SystemColors.GrayText.ToArgb(), box.ForeColor.ToArgb(), "placeholder is gray");

        box.ClearPlaceholder();
        Program.Check(!box.IsShowingPlaceholder, "clear removes placeholder");
        Program.CheckEqual("", box.Text, "text is empty after clear");
        Program.CheckEqual(SystemColors.WindowText.ToArgb(), box.ForeColor.ToArgb(), "text color after clear");

        box.Text = "abc";
        box.RestorePlaceholder();
        Program.Check(!box.IsShowingPlaceholder, "non-empty text keeps placeholder away");
        Program.CheckEqual("abc", box.Value, "value keeps typed text");

        box.Text = "";
        box.RestorePlaceholder();
        Program.Check(box.IsShowingPlaceholder, "empty text restores placeholder");
        Program.CheckEqual("ここにキーワードを入力して試し打ち", box.Text, "placeholder text returns");
    }
}

static class IdentifierFormTests
{
    public static void Run()
    {
        Console.WriteLine("KeyboardIdentifierForm");

        var (dir, store) = Program.TempStore();
        try
        {
            store.Save(new[]
            {
                new DeviceAssignment("vid_352d&pid_2380", DeviceLayout.Us, "e元素"),
                new DeviceAssignment("vid_046d&pid_c534", DeviceLayout.Jis, "ロジクール"),
            });

            using var raw = new RawInputSource();
            using var form = new KeyboardIdentifierForm(store, raw);
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-2000, -2000);
            form.Show();
            Application.DoEvents();

            var list = Find<ListView>(form);
            Program.Check(list is not null, "list view exists");
            Program.CheckEqual(2, list!.Items.Count, "two rows are listed");

            // エイリアスが表示されている
            Program.CheckEqual("e元素", list.Items[0].Text, "alias is shown in the list");
            Program.CheckEqual("vid_352d&pid_2380", list.Items[0].SubItems[1].Text, "device key is shown");
            Program.CheckEqual("US", list.Items[0].SubItems[2].Text, "layout is shown");

            // 試し打ち欄。開いたときにフォーカスが移るので、プレースホルダは消えている。
            var testBox = Find<PlaceholderTextBox>(form);
            Program.Check(testBox is not null, "test box exists");
            Program.Check(!testBox!.IsShowingPlaceholder, "test box is focused on open (placeholder cleared)");
            Program.CheckEqual("", testBox.Value, "test box starts empty");
            testBox.RestorePlaceholder();
            Program.Check(testBox.IsShowingPlaceholder, "placeholder returns when empty and unfocused");

            // 試し打ち欄が左右に余白を残して収まる（右が切れない）
            var testPanel = testBox.Parent!;
            Program.Check(testBox.Left >= 8, "test box has left margin");
            Program.Check(testPanel.ClientSize.Width - testBox.Right >= 8, "test box has right margin");

            // ダブルクリックで開くセル編集が再入で落ちない
            var cell = list.Items[0].SubItems[0].Bounds;
            var dblClick = typeof(Control).GetMethod("OnDoubleClick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Program.Check(dblClick is not null, "double click handler is reachable");
            list.Focus();
            var e = new MouseEventArgs(MouseButtons.Left, 2, cell.X + 4, cell.Y + 4, 0);
            var onDbl = typeof(KeyboardIdentifierForm).GetMethod("OnListMouseDoubleClick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Program.Check(onDbl is not null, "cell edit handler exists");
            onDbl!.Invoke(form, new object?[] { list, e });
            Application.DoEvents();

            var editBox = list.Controls.OfType<TextBox>().FirstOrDefault();
            Program.Check(editBox is not null, "alias editor opens on double click");

            // エイリアスを書き換えて Enter で確定 → 再入しても落ちない
            editBox!.Text = "e元素2";
            var keyEvent = new KeyEventArgs(Keys.Enter);
            var onKeyDown = typeof(Control).GetMethod("OnKeyDown",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            onKeyDown!.Invoke(editBox, new object?[] { keyEvent });
            Application.DoEvents();
            Application.DoEvents();

            Program.CheckEqual("e元素2", list.Items[0].Text, "alias is committed on Enter");
            Program.Check(!list.Controls.OfType<TextBox>().Any(), "editor is removed after commit");

            // 保存で devices.json に反映される
            var save = Find<Button>(form);
            Program.Check(save is not null, "save button exists");
            save!.PerformClick();
            Application.DoEvents();

            var saved = store.Load();
            Program.CheckEqual(2, saved.Count, "save keeps both devices");
            Program.CheckEqual("e元素2", saved.First(a => a.DeviceKey == "vid_352d&pid_2380").Alias, "alias is saved");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    public static T? Find<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t)
                return t;
            var found = Find<T>(c);
            if (found is not null)
                return found;
        }

        return null;
    }
}

static class SettingsFormTests
{
    public static void Run()
    {
        Console.WriteLine("SettingsForm");

        var (dir, store) = Program.TempStore();
        try
        {
            store.Save(new[]
            {
                new DeviceAssignment("vid_352d&pid_2380", DeviceLayout.Us, "e元素"),
            });

            using var form = new SettingsForm(store);
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-2000, -2000);
            form.Show();
            Application.DoEvents();

            var boxes = FindAll<TextBox>(form);
            Program.Check(boxes.Any(b => b.Text == "e元素"), "alias is shown in settings");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static List<T> FindAll<T>(Control root) where T : Control
    {
        var result = new List<T>();
        foreach (Control c in root.Controls)
        {
            if (c is T t)
                result.Add(t);
            result.AddRange(FindAll<T>(c));
        }

        return result;
    }
}
