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
    private readonly ToolStripMenuItem _altModifierToggle;
    private readonly ToolStripMenuItem _startupToggle;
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

        _altModifierToggle = new ToolStripMenuItem("Alt を修飾キーにする")
        {
            CheckOnClick = false,
        };
        _altModifierToggle.Click += (_, _) => ToggleAltModifier();

        _startupToggle = new ToolStripMenuItem("PC 起動時に自動で立ち上げる")
        {
            CheckOnClick = false,
        };
        _startupToggle.Click += (_, _) => ToggleStartup();

        var settings = new ToolStripMenuItem("キーボードの割り当て...");
        settings.Click += (_, _) => OpenSettings();

        var identify = new ToolStripMenuItem("キーボードの識別...");
        identify.Click += (_, _) => OpenIdentifier();

        var exit = new ToolStripMenuItem("終了");
        exit.Click += (_, _) => ExitThread();

        _menu = new ContextMenuStrip();
        _menu.Items.Add(_menuKeyToggle);
        _menu.Items.Add(_altModifierToggle);
        _menu.Items.Add(_startupToggle);
        _menu.Items.Add(settings);
        _menu.Items.Add(identify);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exit);
        _menu.Opening += (_, _) =>
        {
            _menuKeyToggle.Checked = _switcher.MenuKeyAsKanji;
            _altModifierToggle.Checked = _switcher.AltAsModifier;
            _startupToggle.Checked = StartupRegistration.IsEnabled();
        };

        _icon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
            Visible = true,
            Text = "KeyMux",
            ContextMenuStrip = _menu,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ReinstallHook();
        };

        // 保存済みのトグル状態を起動時に反映する。
        _switcher.ApplyMenuKeyToggle();
        _remap.AltAsModifier = _switcher.AltAsModifier;
    }

    /// <summary>外れていた回数。左クリックで張り直したときに「黙って外れていた」を数える。</summary>
    private int _silentRemovals;

    /// <summary>左クリックで張り直した回数。</summary>
    private int _reinstalls;

    /// <summary>最後に張り直したときの結果。</summary>
    private ReinstallResult? _lastReinstall;

    /// <summary>
    /// トレイの左クリックでフックを張り直す。Windows は LL フックを黙って外すことがあるので、
    /// 手動で戻せる入口を作っておく。張り直し回数と外れ回数をバルーンで知らせる。
    /// </summary>
    private void ReinstallHook()
    {
        try
        {
            var result = _hook.Reinstall();
            _lastReinstall = result;
            _reinstalls++;
            if (result.SilentlyRemoved)
                _silentRemovals++;

            var text = result.Installed
                ? $"張り直し {_reinstalls} 回 / 外れていた {_silentRemovals} 回"
                : $"張り直せませんでした（張り直し {_reinstalls} 回 / 外れていた {_silentRemovals} 回）";

            _icon.ShowBalloonTip(2000, "KeyMux", text, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "KeyMux", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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

    private void ToggleAltModifier()
    {
        try
        {
            _switcher.AltAsModifier = !_switcher.AltAsModifier;
            _remap.AltAsModifier = _switcher.AltAsModifier;
            _altModifierToggle.Checked = _switcher.AltAsModifier;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "KeyMux", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleStartup()
    {
        try
        {
            _startupToggle.Checked = StartupRegistration.Toggle();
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

    private void OpenIdentifier()
    {
        using var form = new KeyboardIdentifierForm(_deviceStore, _rawInput);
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
