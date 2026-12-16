using KeyMux.Core;
using KeyMux.Windows;

namespace KeyMux.Tray;

/// <summary>
/// 接続中のキーボードに配列を割り当てる設定画面。
/// RawInput で見えているキーボードを機種キー（VID/PID）で並べ、JIS / US / 無視 を選ばせる。
/// エイリアス名もここで編集できる。
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly List<Row> _rows = new();
    private readonly DeviceAssignmentStore _store;

    private sealed class Row
    {
        public required string DeviceKey;
        public required TextBox Alias;
        public required ComboBox Combo;
    }

    public SettingsForm(DeviceAssignmentStore store)
    {
        _store = store;

        Text = "KeyMux 設定";
        Width = 640;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var list = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
        };

        var existing = _store.Load().ToDictionary(a => a.DeviceKey, a => a, StringComparer.OrdinalIgnoreCase);
        var devices = RawInputSource.EnumerateKeyboards();

        int y = 8;
        foreach (var dev in devices)
        {
            existing.TryGetValue(dev.DeviceKey, out var assignment);

            var alias = new TextBox
            {
                Left = 12,
                Top = y,
                Width = 180,
                Text = assignment?.Alias ?? "",
            };

            var label = new Label
            {
                Text = dev.DeviceKey,
                Left = 200,
                Top = y + 4,
                Width = 200,
                AutoEllipsis = true,
            };

            var combo = new ComboBox
            {
                Left = 410,
                Top = y,
                Width = 190,
                DropDownStyle = ComboBoxStyle.DropDownList,
            };
            combo.Items.AddRange(new object[] { "JIS (そのまま)", "US (記号を変換)", "無視" });

            var current = assignment?.Layout ?? DeviceLayout.Jis;
            combo.SelectedIndex = current switch
            {
                DeviceLayout.Us => 1,
                DeviceLayout.Ignore => 2,
                _ => 0,
            };

            list.Controls.Add(alias);
            list.Controls.Add(label);
            list.Controls.Add(combo);
            _rows.Add(new Row { DeviceKey = dev.DeviceKey, Alias = alias, Combo = combo });
            y += 34;
        }

        if (devices.Count == 0)
        {
            list.Controls.Add(new Label
            {
                Text = "キーボードが見つかりません。",
                Left = 12,
                Top = 12,
                Width = 400,
            });
        }

        var save = new Button
        {
            Text = "保存",
            Dock = DockStyle.Bottom,
            Height = 36,
        };
        save.Click += (_, _) => Save();

        Controls.Add(list);
        Controls.Add(save);
    }

    private void Save()
    {
        var assignments = new List<DeviceAssignment>();
        foreach (var row in _rows)
        {
            var layout = row.Combo.SelectedIndex switch
            {
                1 => DeviceLayout.Us,
                2 => DeviceLayout.Ignore,
                _ => DeviceLayout.Jis,
            };
            assignments.Add(new DeviceAssignment(row.DeviceKey, layout, row.Alias.Text));
        }

        _store.Save(assignments);
        DialogResult = DialogResult.OK;
        Close();
    }
}
