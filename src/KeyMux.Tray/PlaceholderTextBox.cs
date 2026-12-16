namespace KeyMux.Tray;

/// <summary>
/// 未入力のときに灰色で趣旨を出すテキストボックス。
/// フォーカスで消え、空のまま外れると戻る。値は <see cref="Value"/> で取る。
/// </summary>
public sealed class PlaceholderTextBox : TextBox
{
    private readonly string _placeholder;
    private bool _showingPlaceholder = true;

    public PlaceholderTextBox(string placeholder)
    {
        _placeholder = placeholder;
        Text = placeholder;
        ForeColor = SystemColors.GrayText;
    }

    /// <summary>今プレースホルダを表示しているか。</summary>
    public bool IsShowingPlaceholder => _showingPlaceholder;

    /// <summary>入力された値。プレースホルダ表示中は空文字。</summary>
    public string Value => _showingPlaceholder ? "" : Text;

    /// <summary>プレースホルダを消して入力を始める。</summary>
    public void ClearPlaceholder()
    {
        if (!_showingPlaceholder)
            return;

        _showingPlaceholder = false;
        Text = "";
        ForeColor = SystemColors.WindowText;
    }

    /// <summary>空ならプレースホルダに戻す。入力があればそのまま。</summary>
    public void RestorePlaceholder()
    {
        if (!_showingPlaceholder && TextLength > 0)
            return;

        _showingPlaceholder = true;
        Text = _placeholder;
        ForeColor = SystemColors.GrayText;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        ClearPlaceholder();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        RestorePlaceholder();
        base.OnLostFocus(e);
    }
}
