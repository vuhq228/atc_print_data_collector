namespace PrinterCollector;

// Các hàm tạo control dùng chung cho 2 tab.
static class Ui
{
    public static Button MakeButton(string text, EventHandler? onClick = null)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(3),
        };
        StyleButton(b);
        if (onClick != null) b.Click += onClick;
        return b;
    }

    // Màu ATC: nút xanh lá, nút Dừng/Gỡ màu đỏ.
    public static readonly Color AtcGreen = ColorTranslator.FromHtml("#00804a");
    public static readonly Color AtcRed = ColorTranslator.FromHtml("#c62828");

    static void StyleButton(Button b)
    {
        var color = b.Text.StartsWith("Dừng") || b.Text.StartsWith("Gỡ") ? AtcRed : AtcGreen;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.UseVisualStyleBackColor = false;
        b.BackColor = color;
        b.ForeColor = Color.White;
        b.Cursor = Cursors.Hand;
        b.EnabledChanged += (_, _) =>
        {
            b.BackColor = b.Enabled ? color : Color.FromArgb(190, 190, 190);
            b.ForeColor = b.Enabled ? Color.White : Color.FromArgb(240, 240, 240);
            b.Cursor = b.Enabled ? Cursors.Hand : Cursors.Default;
        };
    }

    public static Label MakeHint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(3, 0, 3, 8),
    };

    public static ListView MakeList(params (string title, int width)[] columns)
    {
        var lv = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            HideSelection = false,
        };
        foreach (var (title, width) in columns) lv.Columns.Add(title, width);
        return lv;
    }

    public static TextBox MakeLog() => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9F),
    };

    public static void SetAllChecked(ListView lv, bool value)
    {
        foreach (ListViewItem item in lv.Items) item.Checked = value;
    }

    public static string? PickFolder(IWin32Window owner, string current)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Chọn thư mục",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(current) ? current : "",
        };
        return dlg.ShowDialog(owner) == DialogResult.OK ? dlg.SelectedPath : null;
    }
}
