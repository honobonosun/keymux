using KeyMux.Core;
using KeyMux.Windows;

namespace KeyMux.Tray;

/// <summary>
/// トレイ常駐の本体。メニューから設定画面を開き、メニューキー変換とデバイス別リマップを動かす。
/// メッセージループは ApplicationContext が回すので、LL フックも RawInput も同じスレッドで動く。
/// </summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly LayoutSwitcher _switcher;
    private readonly MenuKeyHook _hook;
    private readonly ToolStripMenuItem _menuKeyToggle;
    private readonly RemapEngine _remap;
    private readonly RawInputSource _rawInput;
    private readonly RawInputWindow _rawInputWindow;
    private readonly DeviceAssignmentStore _deviceStore;

    public TrayContext()
    {
        _hook = new MenuKeyHook();
        _switcher = new LayoutSwitcher(
            new ProfileStore(ProfileStore.DefaultPath),
            new BackupStore(BackupStore.DefaultDirectory),
            _hook);

        // B案: RawInput でデバイスを見分け、US 割り当てのキーボードだけ記号を変換する。
        // レジストリには触らない。
        _deviceStore = new DeviceAssignmentStore(DeviceAssignmentStore.DefaultPath);
        _rawInput = new RawInputSource();
        _remap = new RemapEngine();
        _rawInput.KeyEvent += _remap.Observe;
        _rawInputWindow = new RawInputWindow(_rawInput);
        _remap.SetAssignments(_deviceStore.Load());
        _remap.Enabled = true;

        // 配列プロファイルの切り替えは A案（撤回済み）の入口。
        // Preload に配列を足すと IME の入力言語一覧に項目が増えるため、メニューには出さない。

        _menuKeyToggle = new ToolStripMenuItem("メニューキーを半角/全角にする")
        {
            CheckOnClick = false,
        };
        _menuKeyToggle.Click += (_, _) => ToggleMenuKey();

        var settings = new ToolStripMenuItem("キーボードの割り当て...");
        settings.Click += (_, _) => OpenSettings();

        var exit = new ToolStripMenuItem("終了");
        exit.Click += (_, _) => ExitThread();

        _menu = new ContextMenuStrip();
        _menu.Items.Add(_menuKeyToggle);
        _menu.Items.Add(settings);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exit);
        _menu.Opening += (_, _) => _menuKeyToggle.Checked = _switcher.MenuKeyAsKanji;

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = "KeyMux",
            ContextMenuStrip = _menu,
        };

        // 保存済みのトグル状態を起動時に反映する。
        _switcher.ApplyMenuKeyToggle();
    }

    private void ToggleMenuKey()
    {
        try
        {
            _switcher.MenuKeyAsKanji = !_switcher.MenuKeyAsKanji;
            _menuKeyToggle.Checked = _switcher.MenuKeyAsKanji;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "KeyMux", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenSettings()
    {
        using var form = new SettingsForm(_deviceStore);
        if (form.ShowDialog() == DialogResult.OK)
            _remap.SetAssignments(_deviceStore.Load());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hook.Dispose();
            _remap.Dispose();
            _rawInputWindow.Dispose();
            _rawInput.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }

        base.Dispose(disposing);
    }
}
