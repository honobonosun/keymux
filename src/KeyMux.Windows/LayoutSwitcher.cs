using System.Runtime.InteropServices;
using KeyMux.Core;

namespace KeyMux.Windows;

/// <summary>
/// プロファイルの切り替えを 1 か所にまとめる。
/// レジストリ差分 → バックアップ → 適用 → 即時反映 → フックの有効/無効。
/// </summary>
public sealed class LayoutSwitcher
{
    private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint KLF_ACTIVATE = 0x00000001;

    private readonly ProfileStore _store;
    private readonly BackupStore _backups;
    private readonly MenuKeyHook _hook;
    private ProfileDocument _document;

    public LayoutSwitcher(ProfileStore store, BackupStore backups, MenuKeyHook hook)
    {
        _store = store;
        _backups = backups;
        _hook = hook;
        _document = store.Load();
    }

    public ProfileDocument Document => _document;

    public KeyboardLayoutProfile? ActiveProfile =>
        _document.ActiveProfileId is null
            ? null
            : _document.Profiles.FirstOrDefault(p => p.Id == _document.ActiveProfileId);

    /// <summary>
    /// メニューキー→半角/全角フックの有効状態。プロファイルとは独立したトグル。
    /// </summary>
    public bool MenuKeyAsKanji
    {
        get => _document.MenuKeyAsKanji;
        set
        {
            _hook.Enabled = value;
            _document = _document with { MenuKeyAsKanji = value };
            _store.Save(_document);
        }
    }

    /// <summary>保存済みのトグル状態をフックへ反映する（起動時）。</summary>
    public void ApplyMenuKeyToggle() => _hook.Enabled = _document.MenuKeyAsKanji;

    /// <summary>Alt を修飾キーとして扱うか。プロファイルとは独立したトグル。</summary>
    public bool AltAsModifier
    {
        get => _document.AltAsModifier;
        set
        {
            _document = _document with { AltAsModifier = value };
            _store.Save(_document);
        }
    }

    /// <summary>
    /// プロファイルを切り替える。
    /// 1. 全プロファイルを Preload に揃える（差分のみ）
    /// 2. 書き込み前にバックアップを取る
    /// 3. 選んだプロファイルの配列を即時適用する
    /// メニューキー→半角/全角フックはプロファイルと独立したトグルなので触らない。
    /// </summary>
    public SwitchResult SwitchTo(string profileId)
    {
        var profile = _document.Profiles.FirstOrDefault(p => p.Id == profileId)
                      ?? throw new ArgumentException($"プロファイルが見つかりません: {profileId}", nameof(profileId));

        var current = LayoutRegistry.Read();
        var diff = LayoutDiff.Compute(current, _document.Profiles, _document.Managed);

        string? backupPath = null;
        if (!diff.IsEmpty)
        {
            backupPath = _backups.Save(current);
            LayoutRegistry.Apply(diff);
        }

        Activate(profile.LayoutId);

        _document = _document with { Managed = diff.Managed, ActiveProfileId = profileId };
        _store.Save(_document);

        return new SwitchResult(profile, diff, backupPath);
    }

    /// <summary>
    /// 配列を即時反映する。自スレッドに加えて、フォアグラウンドのウィンドウへ
    /// WM_INPUTLANGCHANGEREQUEST を投げて、そのスレッドの配列も切り替える。
    /// </summary>
    private static void Activate(string layoutId)
    {
        var hkl = LoadKeyboardLayout(layoutId, KLF_ACTIVATE);
        if (hkl == IntPtr.Zero)
            return;

        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero)
            PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
    }
}

public sealed record SwitchResult(
    KeyboardLayoutProfile Profile,
    RegistryDiff Diff,
    string? BackupPath);
