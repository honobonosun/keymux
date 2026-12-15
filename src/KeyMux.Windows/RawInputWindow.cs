namespace KeyMux.Windows;

/// <summary>
/// WM_INPUT を受け取るための不可視ウィンドウ。
/// ApplicationContext（フォームを持たないトレイ常駐）でも RawInput を使えるようにする。
/// </summary>
public sealed class RawInputWindow : NativeWindow, IDisposable
{
    private readonly RawInputSource _source;

    public RawInputWindow(RawInputSource source)
    {
        _source = source;

        var cp = new CreateParams
        {
            Caption = "KeyMux RawInput",
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0,
            Style = 0,
        };
        CreateHandle(cp);
        _source.Attach(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        _source.ProcessMessage(m.Msg, m.LParam);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }
}
