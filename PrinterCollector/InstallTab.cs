namespace PrinterCollector;

// Tab 2: Cài máy in. Quét inf, hiện danh sách, cài driver + cổng file + máy in.
public class InstallTab : UserControl
{
    readonly TextBox txtC = new() { Dock = DockStyle.Fill };
    readonly Button btnScan = Ui.MakeButton("Quét");
    readonly CheckBox chkSub = new() { Text = "Quét thư mục con", Checked = true, AutoSize = true };
    readonly CheckBox chkArc = new() { Text = "Mở file .zip / .rar", Checked = true, AutoSize = true };
    readonly CheckBox chkExe = new() { Text = "Mở file .exe tự giải nén", Checked = true, AutoSize = true };
    readonly ProgressBar barScan = new() { Style = ProgressBarStyle.Marquee, Width = 220, Visible = false, Margin = new Padding(3, 5, 8, 3) };
    readonly Label lblScan = new() { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    readonly TextBox txtFilter = new() { PlaceholderText = "Lọc theo tên hoặc hãng", Width = 220 };
    readonly Button btnOnlyNew = Ui.MakeButton("Chỉ máy in chưa cài");
    readonly GroupBox boxList = new() { Text = "Máy in tìm thấy", Dock = DockStyle.Fill, Padding = new Padding(10) };
    readonly ListView lvInf = Ui.MakeList(
        ("Tên máy in (theo file inf)", 260), ("Hãng", 90), ("Hệ điều hành", 90), ("Nguồn file inf", 330), ("Trạng thái", 90));
    readonly TextBox log = Ui.MakeLog();
    readonly Button btnInstall = Ui.MakeButton("Cài máy in đã chọn");

    List<InfEntry> all = new();
    HashSet<string> drivers = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> checkedKeys = new();
    bool onlyNew, rebuilding, installing;
    CancellationTokenSource? cts;

    public InstallTab()
    {
        btnInstall.Enabled = false;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        root.Controls.Add(BuildScanPanel(), 0, 0);
        root.Controls.Add(BuildListPanel(), 0, 1);
        root.Controls.Add(BuildInstallPanel(), 0, 2);
        Controls.Add(root);

        btnScan.Click += async (_, _) => await ScanClickAsync();
        txtFilter.TextChanged += (_, _) => Rebuild();
        btnOnlyNew.Click += (_, _) =>
        {
            onlyNew = !onlyNew;
            btnOnlyNew.Text = onlyNew ? "Hiện tất cả" : "Chỉ máy in chưa cài";
            Rebuild();
        };
        lvInf.ItemChecked += OnItemChecked;
        btnInstall.Click += async (_, _) => await InstallAsync();
    }

    GroupBox BuildScanPanel()
    {
        var opts = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        opts.Controls.Add(chkSub);
        opts.Controls.Add(chkArc);
        opts.Controls.Add(chkExe);

        var status = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        status.Controls.Add(barScan);
        status.Controls.Add(lblScan);

        var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4 };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.Controls.Add(txtC, 0, 0);
        g.Controls.Add(Ui.MakeButton("Chọn...", (_, _) => PickC()), 1, 0);
        g.Controls.Add(btnScan, 2, 0);
        var hint = Ui.MakeHint("Quét cả thư mục con, file .zip, .rar và file .exe tự giải nén (giải nén tạm vào %TEMP%)");
        g.Controls.Add(hint, 0, 1);
        g.SetColumnSpan(hint, 3);
        g.Controls.Add(opts, 0, 2);
        g.SetColumnSpan(opts, 3);
        g.Controls.Add(status, 0, 3);
        g.SetColumnSpan(status, 3);

        var box = new GroupBox { Text = "Thư mục chứa driver (C)", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(g);
        return box;
    }

    GroupBox BuildListPanel()
    {
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        buttons.Controls.Add(txtFilter);
        buttons.Controls.Add(Ui.MakeButton("Chọn tất cả", (_, _) => Ui.SetAllChecked(lvInf, true)));
        buttons.Controls.Add(Ui.MakeButton("Bỏ chọn", (_, _) => Ui.SetAllChecked(lvInf, false)));
        buttons.Controls.Add(btnOnlyNew);

        boxList.Controls.Add(lvInf);
        boxList.Controls.Add(buttons);
        return boxList;
    }

    GroupBox BuildInstallPanel()
    {
        var info = new Label
        {
            Text = @"Cổng khi cài: cổng file riêng cho mỗi máy in, tên cổng = C:\PrnCapture\<tên máy in>.prn (app tự tạo, dùng cho tab In mẫu)",
            AutoSize = true,
        };

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(info, 0, 0);
        left.Controls.Add(log, 0, 1);

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(btnInstall, 1, 0);

        var box = new GroupBox { Text = "Cài đặt", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(row);
        return box;
    }

    void Log(string text) => log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");

    void PickC()
    {
        var p = Ui.PickFolder(this, txtC.Text);
        if (p != null) txtC.Text = p;
    }

    async Task ScanClickAsync()
    {
        if (cts != null) // đang quét: bấm lần nữa để dừng
        {
            cts.Cancel();
            btnScan.Enabled = false;
            lblScan.Text = "Đang dừng...";
            return;
        }

        var dir = txtC.Text.Trim();
        if (!Directory.Exists(dir))
        {
            MessageBox.Show("Thư mục chứa driver (C) không tồn tại.", "Quét");
            return;
        }
        bool arc = chkArc.Checked, exe = chkExe.Checked;
        if ((arc || exe) && !SevenZip.Available)
        {
            Log("Thiếu 7z.exe hoặc 7z.dll cạnh app, bỏ qua file nén và exe tự giải nén.");
            arc = exe = false;
        }

        cts = new CancellationTokenSource();
        var ct = cts.Token;
        UpdateInstallButton();
        btnScan.Text = "Dừng";
        barScan.Visible = true;
        lblScan.Text = "Đang quét...";
        Log($"Quét {dir}");
        try
        {
            Scanner.CleanTemp();
            var scanner = new Scanner(dir, chkSub.Checked, arc, exe, new Progress<string>(s => lblScan.Text = s), ct);
            await Task.Run(() => scanner.RunAsync(), ct);

            try
            {
                drivers = await DriverService.ListAsync();
            }
            catch (Exception ex)
            {
                drivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Log("Không đọc được danh sách driver đã cài: " + ex.Message);
            }

            all = scanner.Entries.OrderBy(x => x.Model, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Arch).ToList();
            checkedKeys.Clear();
            Rebuild();
            lblScan.Text = $"Xong · {scanner.InfCount} file inf máy in · {all.Count} model";
            Log($"Xong: {scanner.InfCount} file inf máy in, {all.Count} model.");
            foreach (var w in scanner.Warnings.Take(20)) Log(w);
            if (scanner.Warnings.Count > 20) Log($"... và {scanner.Warnings.Count - 20} cảnh báo khác.");
        }
        catch (OperationCanceledException)
        {
            lblScan.Text = "Đã dừng";
            Log("Đã dừng quét.");
        }
        catch (Exception ex)
        {
            lblScan.Text = "Lỗi";
            Log("Lỗi quét: " + ex.Message);
        }
        finally
        {
            cts?.Dispose();
            cts = null;
            UpdateInstallButton();
            btnScan.Text = "Quét";
            btnScan.Enabled = true;
            barScan.Visible = false;
        }
    }

    bool IsInstalled(InfEntry e) => drivers.Contains(e.Model);

    void Rebuild()
    {
        IEnumerable<InfEntry> view = all;
        var q = txtFilter.Text.Trim();
        if (q.Length > 0)
            view = view.Where(x => x.Model.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                                   x.Manufacturer.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        if (onlyNew) view = view.Where(x => !IsInstalled(x));

        rebuilding = true;
        lvInf.BeginUpdate();
        lvInf.Items.Clear();
        foreach (var e in view)
        {
            var item = new ListViewItem(new[] { e.Model, e.Manufacturer, e.Arch, e.Source, IsInstalled(e) ? "Đã cài" : "Chưa cài" })
            {
                Tag = e,
                Checked = checkedKeys.Contains(e.Key),
            };
            lvInf.Items.Add(item);
        }
        lvInf.EndUpdate();
        rebuilding = false;
        boxList.Text = $"Máy in tìm thấy ({lvInf.Items.Count}/{all.Count})";
        UpdateInstallButton();
    }

    void OnItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (rebuilding || e.Item.Tag is not InfEntry entry) return;
        if (e.Item.Checked) checkedKeys.Add(entry.Key);
        else checkedKeys.Remove(entry.Key);
        UpdateInstallButton();
    }

    void UpdateInstallButton()
    {
        btnInstall.Text = checkedKeys.Count > 0 ? $"Cài {checkedKeys.Count} máy in đã chọn" : "Cài máy in đã chọn";
        btnInstall.Enabled = !installing && cts == null && checkedKeys.Count > 0;
    }

    async Task InstallAsync()
    {
        // Cùng tên model có thể xuất hiện ở nhiều file inf: chỉ cài một lần.
        var picked = all.Where(x => checkedKeys.Contains(x.Key))
            .GroupBy(x => x.Model, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        if (picked.Count == 0) return;

        var msg = $"Cài {picked.Count} máy in?{Environment.NewLine}{Environment.NewLine}" +
                  @"Mỗi máy in: cài driver từ file inf, tạo cổng file C:\PrnCapture\<tên model>.prn và thêm máy in vào Windows (tên máy in = tên model).";
        var dupes = checkedKeys.Count - picked.Count;
        if (dupes > 0) msg += $"{Environment.NewLine}({dupes} dòng trùng tên model sẽ bỏ qua.)";
        if (MessageBox.Show(msg, "Cài máy in", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        installing = true;
        UpdateInstallButton();
        btnScan.Enabled = false;
        int ok = 0, fail = 0;
        try
        {
            foreach (var e in picked)
            {
                lblScan.Text = $"Đang cài {e.Model} ({ok + fail + 1}/{picked.Count})...";
                Log($"{e.Model}: đang cài...");
                try
                {
                    await InstallService.InstallAsync(e);
                    Log($"{e.Model}: đã cài, cổng {InstallService.PortPath(e.Model)}");
                    checkedKeys.RemoveWhere(k => k.StartsWith(e.Model + "|", StringComparison.OrdinalIgnoreCase));
                    ok++;
                }
                catch (Exception ex)
                {
                    Log($"{e.Model}: LỖI: {ex.Message}");
                    fail++;
                }
            }

            try
            {
                drivers = await DriverService.ListAsync();
            }
            catch (Exception ex)
            {
                Log("Không đọc lại được danh sách driver đã cài: " + ex.Message);
            }
            Rebuild();
            lblScan.Text = $"Cài xong: {ok} thành công, {fail} lỗi";
            Log($"Cài xong: {ok} thành công, {fail} lỗi. Sang tab In mẫu bấm Làm mới để thấy máy in mới.");
        }
        finally
        {
            installing = false;
            btnScan.Enabled = true;
            UpdateInstallButton();
        }
    }
}
