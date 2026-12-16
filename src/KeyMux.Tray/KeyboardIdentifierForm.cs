using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using KeyMux.Core;
using KeyMux.Windows;

namespace KeyMux.Tray;

/// <summary>
/// 最後に打鍵したキーボードを識別し、エイリアスと割り当てを編集する画面。
/// キーボードの図面を描き、押したキーを光らせる。US / JIS の表示を切り替えられる。
/// ウィンドウは通常は固定サイズ、画面の作業領域に収まらないときだけ可変にする。
/// </summary>
public sealed class KeyboardIdentifierForm : Form
{
    private const int HeaderHeight = 96;
    private const int DiagramHeight = 300;
    private const int TestBoxHeight = 44;
    private const int SaveHeight = 36;

    private readonly DeviceAssignmentStore _store;
    private readonly RawInputSource _rawInput;
    private readonly Dictionary<string, DeviceAssignment> _assignments =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Panel _header;
    private readonly Label _deviceLabel;
    private readonly Label _detailLabel;
    private readonly CheckBox _jisToggle;
    private readonly DiagramPanel _diagram;
    private readonly Panel _testPanel;
    private readonly PlaceholderTextBox _testBox;
    private readonly ListView _listView;
    private readonly Button _save;

    private TextBox? _editBox;
    private ComboBox? _editCombo;

    private string? _lastDeviceKey;
    private string? _lastDeviceKeyBefore;
    private bool _suppressToggle;

    private const string TestBoxHint = "ここにキーワードを入力して試し打ち";

    private sealed class Row
    {
        public required string DeviceKey;
        public required ListViewItem Item;
    }

    private readonly List<Row> _rows = new();

    public KeyboardIdentifierForm(DeviceAssignmentStore store, RawInputSource rawInput)
    {
        _store = store;
        _rawInput = rawInput;

        foreach (var a in _store.Load())
            _assignments[a.DeviceKey] = a;

        Text = "KeyMux キーボードの識別";
        StartPosition = FormStartPosition.CenterScreen;

        // 通常は固定サイズ。画面の作業領域に収まらないときだけ可変にする（最低解像度の保険）。
        const int preferredWidth = 920;
        const int preferredHeight = 700;
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        var fits = work.Width - 40 >= preferredWidth && work.Height - 40 >= preferredHeight;

        if (fits)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(preferredWidth, preferredHeight);
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            MinimumSize = new Size(560, 480);
            ClientSize = new Size(
                Math.Min(preferredWidth, Math.Max(560, work.Width - 40)),
                Math.Min(preferredHeight, Math.Max(480, work.Height - 40)));
        }

        var width = ClientSize.Width;

        _header = new Panel
        {
            Dock = DockStyle.Top,
            Height = HeaderHeight,
        };

        _header.Controls.Add(new Label
        {
            Text = "最後に押したキーボード:",
            Location = new Point(12, 8),
            AutoSize = true,
        });

        _deviceLabel = new Label
        {
            Text = "キーを押してください",
            Location = new Point(12, 26),
            Size = new Size(width - 180, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Font = new Font(Font.FontFamily, 16f, FontStyle.Bold),
            AutoEllipsis = true,
        };

        _detailLabel = new Label
        {
            Text = "",
            Location = new Point(12, 64),
            Size = new Size(width - 24, 22),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            AutoEllipsis = true,
        };

        _diagram = new DiagramPanel
        {
            Dock = DockStyle.Top,
            Height = DiagramHeight,
        };

        _jisToggle = new CheckBox
        {
            Text = "JIS 表示",
            Location = new Point(width - 130, 30),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            AutoSize = true,
        };
        _jisToggle.CheckedChanged += (_, _) =>
        {
            if (_suppressToggle)
                return;
            _diagram.SetJisMode(_jisToggle.Checked);
        };

        _header.Controls.Add(_deviceLabel);
        _header.Controls.Add(_detailLabel);
        _header.Controls.Add(_jisToggle);

        // 試し打ち用の入力欄。未入力のときは灰色で趣旨を出す。
        // Dock=Top のパネルは子を足す時点で幅が既定値なので、Anchor ではなく Padding + Dock=Fill で左右を揃える。
        _testPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = TestBoxHeight,
            Padding = new Padding(12, 8, 12, 8),
        };

        _testBox = new PlaceholderTextBox(TestBoxHint)
        {
            Dock = DockStyle.Fill,
        };
        _testPanel.Controls.Add(_testBox);

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            LabelEdit = false,
            HideSelection = false,
            MultiSelect = false,
        };
        _listView.Columns.Add("エイリアス", 180);
        _listView.Columns.Add("識別子", 260);
        _listView.Columns.Add("割り当て", 140);
        _listView.MouseDoubleClick += OnListMouseDoubleClick;

        _save = new Button
        {
            Text = "保存",
            Dock = DockStyle.Bottom,
            Height = SaveHeight,
        };
        _save.Click += (_, _) => Save();

        Controls.Add(_listView);
        Controls.Add(_testPanel);
        Controls.Add(_diagram);
        Controls.Add(_header);
        Controls.Add(_save);

        // 接続中のキーボードと、保存済みの割り当てを並べる。
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dev in RawInputSource.EnumerateKeyboards())
        {
            if (seen.Add(dev.DeviceKey))
                AddRow(dev.DeviceKey);
        }

        foreach (var a in _assignments.Values)
        {
            if (seen.Add(a.DeviceKey))
                AddRow(a.DeviceKey);
        }

        if (_rows.Count == 0)
        {
            _listView.Items.Add(new ListViewItem("キーボードが見つかりません。"));
        }

        Shown += (_, _) =>
        {
            _rawInput.KeyEvent += OnKeyEvent;
            // フォーカスを試し打ち欄に置く。ListView は IME 非対応なので、
            // メニューキーの VK_KANJI 注入で IME を切り替えられるようにする。
            _testBox.Focus();
        };
        FormClosed += (_, _) => _rawInput.KeyEvent -= OnKeyEvent;
        Resize += (_, _) => FitColumns();
        FitColumns();
    }

    private void FitColumns()
    {
        if (_listView.Columns.Count < 3)
            return;

        int others = _listView.Columns[0].Width + _listView.Columns[2].Width;
        int rest = _listView.ClientSize.Width - others - 4;
        _listView.Columns[1].Width = Math.Max(160, rest);
    }

    private void AddRow(string deviceKey)
    {
        var layout = _assignments.TryGetValue(deviceKey, out var existing) ? existing.Layout : DeviceLayout.Jis;
        var alias = _assignments.TryGetValue(deviceKey, out var a) ? a.Alias ?? "" : "";

        var item = new ListViewItem(alias);
        item.SubItems.Add(deviceKey);
        item.SubItems.Add(LayoutText(layout));
        item.Tag = deviceKey;
        _listView.Items.Add(item);
        _rows.Add(new Row { DeviceKey = deviceKey, Item = item });
    }

    // ---- セルのインライン編集（ダブルクリック） ----

    private void OnListMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        var hit = _listView.HitTest(e.Location);
        if (hit.Item is null || hit.SubItem is null)
            return;

        var key = hit.Item.Tag as string;
        if (key is null)
            return;

        int column = hit.Item.SubItems.IndexOf(hit.SubItem);
        if (column == 0)
            BeginAliasEdit(hit.Item, hit.SubItem.Bounds);
        else if (column == 2)
            BeginLayoutEdit(hit.Item, hit.SubItem.Bounds);
    }

    private bool _endingEdit;

    /// <summary>
    /// セル編集中のコントロールを片付ける。
    /// Remove すると LostFocus が同期的に再入するので、先にフィールドを null にして再入を止める。
    /// </summary>
    private void EndCellEdit()
    {
        if (_endingEdit)
            return;

        _endingEdit = true;
        try
        {
            var box = _editBox;
            _editBox = null;
            if (box is not null)
            {
                _listView.Controls.Remove(box);
                box.Dispose();
            }

            var combo = _editCombo;
            _editCombo = null;
            if (combo is not null)
            {
                _listView.Controls.Remove(combo);
                combo.Dispose();
            }
        }
        finally
        {
            _endingEdit = false;
        }
    }

    private void BeginAliasEdit(ListViewItem item, Rectangle bounds)
    {
        EndCellEdit();

        var key = item.Tag as string;
        if (key is null)
            return;

        var box = new TextBox
        {
            Bounds = new Rectangle(bounds.X, bounds.Y, Math.Max(120, bounds.Width), bounds.Height),
            Text = item.Text,
        };

        box.KeyDown += (_, ev) =>
        {
            if (ev.KeyCode != Keys.Enter)
            {
                if (ev.KeyCode == Keys.Escape)
                {
                    ev.Handled = true;
                    ev.SuppressKeyPress = true;
                    BeginInvoke(EndCellEdit);
                }

                return;
            }

            // IME の変換中は Enter が「変換の確定」なので、セルの編集は確定しない。
            if (IsImeComposing(box.Handle))
                return;

            ev.Handled = true;
            ev.SuppressKeyPress = true;
            CommitAlias(item, key, box.Text);
            BeginInvoke(EndCellEdit);
        };
        box.LostFocus += (_, _) =>
        {
            if (_editBox is null)
                return;
            CommitAlias(item, key, box.Text);
            BeginInvoke(EndCellEdit);
        };

        _editBox = box;
        _listView.Controls.Add(box);
        box.SelectAll();
        box.Focus();
    }

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr hWnd);

    [DllImport("imm32.dll")]
    private static extern bool ImmGetOpenStatus(IntPtr hIMC);

    [DllImport("imm32.dll")]
    private static extern bool ImmGetConversionStatus(IntPtr hIMC, out int conversion, out int sentence);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

    /// <summary>IME が変換中（未確定の文字がある）か。Enter を変換の確定に使わせるために見る。</summary>
    private static bool IsImeComposing(IntPtr hwnd)
    {
        var imc = ImmGetContext(hwnd);
        if (imc == IntPtr.Zero)
            return false;

        try
        {
            if (!ImmGetOpenStatus(imc))
                return false;

            // 変換中は未確定文字列がある。コンポジション文字列の長さで判定する。
            int length = ImmGetCompositionStringW(imc, GcsCompStr, IntPtr.Zero, 0);
            return length > 0;
        }
        finally
        {
            ImmReleaseContext(hwnd, imc);
        }
    }

    private const int GcsCompStr = 0x0008;

    [DllImport("imm32.dll", EntryPoint = "ImmGetCompositionStringW")]
    private static extern int ImmGetCompositionStringW(IntPtr hIMC, int index, IntPtr buf, int len);

    private void CommitAlias(ListViewItem item, string key, string text)
    {
        var alias = text.Trim();
        item.Text = alias;
        _assignments[key] = _assignments.TryGetValue(key, out var a)
            ? a with { Alias = alias.Length == 0 ? null : alias }
            : new DeviceAssignment(key, DeviceLayout.Jis, alias.Length == 0 ? null : alias);

        if (string.Equals(_lastDeviceKey, key, StringComparison.OrdinalIgnoreCase))
            _deviceLabel.Text = alias.Length == 0 ? key : alias;
    }

    private void BeginLayoutEdit(ListViewItem item, Rectangle bounds)
    {
        EndCellEdit();

        var key = item.Tag as string;
        if (key is null)
            return;

        var combo = new ComboBox
        {
            Bounds = new Rectangle(bounds.X, bounds.Y, Math.Max(120, bounds.Width), bounds.Height),
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        combo.Items.AddRange(new object[] { "JIS (そのまま)", "US (記号を変換)", "無視" });

        var current = _assignments.TryGetValue(key, out var a) ? a.Layout : DeviceLayout.Jis;
        combo.SelectedIndex = current switch
        {
            DeviceLayout.Us => 1,
            DeviceLayout.Ignore => 2,
            _ => 0,
        };

        combo.SelectedIndexChanged += (_, _) =>
        {
            var next = combo.SelectedIndex switch
            {
                1 => DeviceLayout.Us,
                2 => DeviceLayout.Ignore,
                _ => DeviceLayout.Jis,
            };

            _assignments[key] = _assignments.TryGetValue(key, out var existing)
                ? existing with { Layout = next }
                : new DeviceAssignment(key, next);
            item.SubItems[2].Text = LayoutText(next);

            if (string.Equals(_lastDeviceKey, key, StringComparison.OrdinalIgnoreCase))
                ApplyDiagramMode(next);

            // 自分のイベントの中で自分を Dispose しないよう、後ろへ回す。
            BeginInvoke(EndCellEdit);
        };
        combo.LostFocus += (_, _) => BeginInvoke(EndCellEdit);

        _editCombo = combo;
        _listView.Controls.Add(combo);
        combo.Focus();
        combo.DroppedDown = true;
    }

    private void OnKeyEvent(RawKeyboardEvent e)
    {
        _diagram.SetKey(e.ScanCode, e.IsExtended, e.IsKeyDown);

        if (!e.IsKeyDown)
            return;

        _lastDeviceKey = e.DeviceKey;

        if (!_assignments.ContainsKey(e.DeviceKey))
        {
            var known = _rows.Any(r => string.Equals(r.DeviceKey, e.DeviceKey, StringComparison.OrdinalIgnoreCase));
            if (!known)
                AddRow(e.DeviceKey);
        }

        var layout = _assignments.TryGetValue(e.DeviceKey, out var a) ? a.Layout : DeviceLayout.Jis;
        var alias = _assignments.TryGetValue(e.DeviceKey, out var a2) ? a2.Alias : null;
        var display = string.IsNullOrWhiteSpace(alias) ? e.DeviceKey : alias!;

        _deviceLabel.Text = display;
        _detailLabel.Text =
            $"{e.DeviceKey}  /  {LayoutText(layout)}  /  Scan 0x{e.ScanCode:X2}  VK 0x{e.VKey:X2}" +
            (e.IsExtended ? "  (拡張)" : "");

        // デバイスが変わったときだけ、図面の表示をその割り当てに合わせる。
        if (!string.Equals(_lastDeviceKeyBefore, e.DeviceKey, StringComparison.OrdinalIgnoreCase))
        {
            _lastDeviceKeyBefore = e.DeviceKey;
            ApplyDiagramMode(layout);
        }
    }

    private void ApplyDiagramMode(DeviceLayout layout)
    {
        _suppressToggle = true;
        _jisToggle.Checked = layout != DeviceLayout.Us;
        _suppressToggle = false;
        _diagram.SetJisMode(_jisToggle.Checked);
    }

    private static string LayoutText(DeviceLayout layout) => layout switch
    {
        DeviceLayout.Us => "US",
        DeviceLayout.Ignore => "無視",
        _ => "JIS",
    };

    private void Save()
    {
        var assignments = new List<DeviceAssignment>();
        foreach (var row in _rows)
        {
            var layout = _assignments.TryGetValue(row.DeviceKey, out var a) ? a.Layout : DeviceLayout.Jis;
            assignments.Add(new DeviceAssignment(row.DeviceKey, layout, row.Item.Text));
        }

        _store.Save(assignments);

        foreach (var a in assignments)
        {
            _assignments[a.DeviceKey] = a with
            {
                Alias = string.IsNullOrWhiteSpace(a.Alias) ? null : a.Alias!.Trim(),
            };
        }

        if (_lastDeviceKey is not null && _assignments.TryGetValue(_lastDeviceKey, out var last))
        {
            _deviceLabel.Text = last.DisplayName;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>
    /// キーボードの図面を描くパネル。押しているキーを強調し、最後に押したキーを薄く残す。
    /// 幅と高さの両方に収まるようキーの大きさを決めるので、ウィンドウを変えても見切れない。
    /// </summary>
    private sealed class DiagramPanel : Panel
    {
        private readonly HashSet<(ushort Scan, bool Ext)> _down = new();
        private (ushort Scan, bool Ext)? _last;

        public bool JisMode { get; private set; }

        public DiagramPanel()
        {
            DoubleBuffered = true;
            Resize += (_, _) => Invalidate();
        }

        public void SetJisMode(bool jis)
        {
            JisMode = jis;
            Invalidate();
        }

        public void SetKey(ushort scanCode, bool extended, bool isDown)
        {
            var key = (scanCode, extended);
            if (isDown)
            {
                _down.Add(key);
                _last = key;
            }
            else
            {
                _down.Remove(key);
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(250, 250, 250));

            const float pad = 8f;
            int rows = KeyboardDiagram.Rows.Count;
            float unitW = (ClientSize.Width - pad * 2) / 15f;
            float unitH = (ClientSize.Height - pad * 2) / (rows * 0.95f);
            float unit = Math.Min(unitW, unitH);
            if (unit <= 0)
                return;

            float rowH = unit * 0.95f;
            float xStart = pad + Math.Max(0f, (ClientSize.Width - pad * 2 - unit * 15f) / 2f);
            float y = pad;

            using var fill = new SolidBrush(Color.FromArgb(245, 245, 245));
            using var downFill = new SolidBrush(Color.FromArgb(255, 196, 64));
            using var lastFill = new SolidBrush(Color.FromArgb(255, 236, 190));
            using var border = new Pen(Color.FromArgb(170, 170, 170));
            using var downBorder = new Pen(Color.FromArgb(200, 120, 0), 2f);
            using var textBrush = new SolidBrush(Color.FromArgb(40, 40, 40));
            using var font = new Font(Font.FontFamily, Math.Max(6f, unit * 0.16f));
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };

            foreach (var row in KeyboardDiagram.Rows)
            {
                float x = xStart;
                foreach (var key in row)
                {
                    if (key.JisOnly && !JisMode)
                        continue;

                    float w = (float)key.WidthFor(JisMode) * unit;
                    if (!key.IsSpacer)
                    {
                        var rect = new RectangleF(x + 1, y + 1, w - 2, rowH - 2);
                        var id = (key.ScanCode, key.Extended);
                        bool isDown = _down.Contains(id);
                        bool isLast = _last == id;

                        g.FillRectangle(isDown ? downFill : isLast ? lastFill : fill, rect);
                        g.DrawRectangle(isDown ? downBorder : border, rect.X, rect.Y, rect.Width, rect.Height);

                        if (!string.IsNullOrEmpty(key.LabelFor(JisMode)))
                            g.DrawString(key.LabelFor(JisMode), font, textBrush, rect, format);
                    }

                    x += w;
                }

                y += rowH;
            }
        }
    }
}
