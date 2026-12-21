namespace PrinterCollector;

// Tab 3: Gỡ máy in. Chọn nhiều máy in và gỡ một loạt (job, máy in, cổng file của app, tuỳ chọn driver).
public class RemoveTab : UserControl
{
    readonly TextBox txtFilter = new() { PlaceholderText = "Lọc theo tên máy in", Width = 220 };
    readonly Button btnOnlyApp = Ui.MakeButton("Chỉ máy in cổng file của app");
    readonly ListView lv = Ui.MakeList(("Tên máy in", 240), ("Driver", 230), ("Cổng", 260), ("Loại", 110));
    readonly CheckBox chkJobs = new() { Text = "Xoá job đang chờ trước khi gỡ", Checked = true, AutoSize = true };
    readonly CheckBox chkPort = new() { Text = @"Gỡ cả cổng file C:\PrnCapture do app tạo (cổng USB, 9100... không bị đụng tới)", Checked = true, AutoSize = true };
    readonly CheckBox chkDriver = new() { Text = "Gỡ cả driver nếu không còn máy in nào dùng (driver có thể dùng chung, mặc định không tick)", AutoSize = true };
    readonly ProgressBar bar = new() { Dock = DockStyle.Top };
    readonly Label lblProgress = new() { Text = "Sẵn sàng", AutoSize = true };
    readonly TextBox log = Ui.MakeLog();
    readonly Button btnRemove = Ui.MakeButton("Gỡ máy in đã chọn");
    readonly Button btnStop = Ui.MakeButton("Dừng");

    List<(PrinterInfo P, string Kind)> all = new();
    readonly HashSet<string> checkedNames = new();
    bool onlyApp, rebuilding, running;
    CancellationTokenSource? cts;

    const string KindReal = "Máy in thật", KindApp = "Cổng file app", KindNet = "Máy in mạng", KindSys = "Hệ thống";

    public RemoveTab()
    {
        btnRemove.Enabled = false;
        btnStop.Enabled = false;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        root.Controls.Add(BuildListPanel(), 0, 0);
        root.Controls.Add(BuildOptionPanel(), 0, 1);
        root.Controls.Add(BuildRunPanel(), 0, 2);
        Controls.Add(root);

        txtFilter.TextChanged += (_, _) => Rebuild();
        btnOnlyApp.Click += (_, _) =>
        {
            onlyApp = !onlyApp;
            btnOnlyApp.Text = onlyApp ? "Hiện tất cả" : "Chỉ máy in cổng file của app";
            Rebuild();
        };
        lv.ItemCheck += (_, e) =>
        {
            if (!rebuilding && e.NewValue == CheckState.Checked && lv.Items[e.Index].Tag as string == KindSys)
                e.NewValue = CheckState.Unchecked; // máy in hệ thống không cho chọn
        };
        lv.ItemChecked += (_, e) =>
        {
            if (rebuilding) return;
            if (e.Item.Checked) checkedNames.Add(e.Item.Text); else checkedNames.Remove(e.Item.Text);
            UpdateButtons();
        };
        btnRemove.Click += async (_, _) => await RemoveAsync();
        btnStop.Click += (_, _) => { cts?.Cancel(); btnStop.Enabled = false; };
        Load += async (_, _) => await RefreshAsync();
    }

    GroupBox BuildListPanel()
    {
        var bar2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        bar2.Controls.Add(txtFilter);
        bar2.Controls.Add(Ui.MakeButton("Chọn tất cả", (_, _) => SetAll(true)));
        bar2.Controls.Add(Ui.MakeButton("Bỏ chọn", (_, _) => SetAll(false)));
        bar2.Controls.Add(Ui.MakeButton("Làm mới", async (_, _) => await RefreshAsync()));
        bar2.Controls.Add(btnOnlyApp);

        var box = new GroupBox { Text = "Máy in đã cài trên máy", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(lv);
        box.Controls.Add(bar2);
        return box;
    }

    GroupBox BuildOptionPanel()
    {
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        flow.Controls.Add(chkJobs);
        flow.Controls.Add(chkPort);
        flow.Controls.Add(chkDriver);
        var box = new GroupBox { Text = "Tuỳ chọn khi gỡ", Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10) };
        box.Controls.Add(flow);
        return box;
    }

    GroupBox BuildRunPanel()
    {
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        buttons.Controls.Add(btnRemove);
        buttons.Controls.Add(btnStop);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(lblProgress, 0, 0);
        left.Controls.Add(bar, 0, 1);
        left.Controls.Add(log, 0, 2);

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(buttons, 1, 0);

        var box = new GroupBox { Text = "Thực hiện", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(row);
        return box;
    }

    void Log(string text) => log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");

    static bool IsAppPort(string port) =>
        port.StartsWith(CaptureService.CaptureDir + @"\", StringComparison.OrdinalIgnoreCase) &&
        port.EndsWith(".prn", StringComparison.OrdinalIgnoreCase);

    static string KindOf(PrinterInfo p)
    {
        if (p.DriverName.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) ||
            p.DriverName.StartsWith("Send to Microsoft", StringComparison.OrdinalIgnoreCase)) return KindSys;
        if (IsAppPort(p.PortName)) return KindApp;
        if (new[] { "WSD", "http", "ipp", "IP_" }.Any(x => p.PortName.StartsWith(x, StringComparison.OrdinalIgnoreCase))) return KindNet;
        return KindReal;
    }

    async Task RefreshAsync()
    {
        if (running) return;
        try
        {
            var list = await PrinterService.ListAsync();
            all = list.Select(p => (p, KindOf(p))).ToList();
            checkedNames.RemoveWhere(n => !all.Any(a => a.P.Name == n));
            Rebuild();
            Log($"Đã nạp {all.Count} máy in.");
        }
        catch (Exception ex)
        {
            Log("Lỗi đọc danh sách máy in: " + ex.Message);
        }
    }

    void Rebuild()
    {
        rebuilding = true;
        lv.BeginUpdate();
        lv.Items.Clear();
        var f = txtFilter.Text.Trim();
        foreach (var (p, kind) in all)
        {
            if (onlyApp && kind != KindApp) continue;
            if (f.Length > 0 && p.Name.IndexOf(f, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            var item = new ListViewItem(new[] { p.Name, p.DriverName, p.PortName, kind }) { Tag = kind };
            if (kind == KindSys) item.ForeColor = SystemColors.GrayText;
            else item.Checked = checkedNames.Contains(p.Name);
            lv.Items.Add(item);
        }
        lv.EndUpdate();
        rebuilding = false;
        UpdateButtons();
    }

    void SetAll(bool value)
    {
        foreach (ListViewItem it in lv.Items)
            if (it.Tag as string != KindSys) it.Checked = value;
    }

    void UpdateButtons()
    {
        int n = checkedNames.Count;
        btnRemove.Text = n > 0 ? $"Gỡ {n} máy in đã chọn" : "Gỡ máy in đã chọn";
        btnRemove.Enabled = n > 0 && !running;
    }

    async Task RemoveAsync()
    {
        var targets = all.Where(a => checkedNames.Contains(a.P.Name) && a.Kind != KindSys).Select(a => a.P).ToList();
        if (targets.Count == 0) return;

        var names = string.Join(Environment.NewLine, targets.Take(15).Select(p => "  • " + p.Name));
        if (targets.Count > 15) names += Environment.NewLine + $"  ... và {targets.Count - 15} máy in khác";
        var msg = $"Gỡ {targets.Count} máy in sau khỏi Windows?{Environment.NewLine}{Environment.NewLine}{names}{Environment.NewLine}{Environment.NewLine}Không hoàn tác được.";
        if (MessageBox.Show(this, msg, "Gỡ máy in", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;

        bool jobs = chkJobs.Checked, port = chkPort.Checked, drv = chkDriver.Checked;
        running = true;
        cts = new CancellationTokenSource();
        btnStop.Enabled = true;
        btnRemove.Enabled = false;
        bar.Maximum = targets.Count;
        bar.Value = 0;
        int ok = 0, fail = 0;
        try
        {
            foreach (var p in targets)
            {
                if (cts.IsCancellationRequested) { Log("Đã dừng."); break; }
                lblProgress.Text = $"Đang gỡ {p.Name} ({ok + fail + 1}/{targets.Count})";
                try
                {
                    var note = await RemoveOneAsync(p, jobs, port, drv, cts.Token);
                    Log($"{p.Name}: đã gỡ" + (note.Length > 0 ? " · " + note : ""));
                    ok++;
                    checkedNames.Remove(p.Name);
                }
                catch (OperationCanceledException) { Log("Đã dừng."); break; }
                catch (Exception ex)
                {
                    Log($"{p.Name}: LỖI - {ex.Message}");
                    fail++;
                }
                bar.Value = Math.Min(bar.Maximum, ok + fail);
            }
        }
        finally
        {
            running = false;
            btnStop.Enabled = false;
            lblProgress.Text = $"Xong: {ok} thành công, {fail} lỗi";
            Log(lblProgress.Text);
            cts.Dispose();
            cts = null;
            await RefreshAsync();
        }
    }

    static async Task<string> RemoveOneAsync(PrinterInfo p, bool jobs, bool port, bool drv, CancellationToken ct)
    {
        var q = CaptureService.Q;
        var s = "";
        if (jobs)
            s += $"Get-PrintJob -PrinterName {q(p.Name)} -ErrorAction SilentlyContinue | Remove-PrintJob -ErrorAction SilentlyContinue; ";
        s += $"Remove-Printer -Name {q(p.Name)}; ";
        if (port && IsAppPort(p.PortName))
            s += $"if (-not (Get-Printer | Where-Object {{ $_.PortName -eq {q(p.PortName)} }})) {{ " +
                 $"try {{ Remove-PrinterPort -Name {q(p.PortName)}; Write-Output 'đã gỡ cổng file' }} catch {{ Write-Output ('cổng file: ' + $_.Exception.Message) }} }}; ";
        if (drv && p.DriverName.Length > 0)
            s += $"if (-not (Get-Printer | Where-Object {{ $_.DriverName -eq {q(p.DriverName)} }})) {{ " +
                 $"try {{ Remove-PrinterDriver -Name {q(p.DriverName)}; Write-Output 'đã gỡ driver' }} catch {{ Write-Output ('driver giữ lại: ' + $_.Exception.Message) }} }} " +
                 "else { Write-Output 'driver còn máy in khác dùng, giữ lại' }; ";
        var r = await CaptureService.RunPsAsync(s, ct);
        if (r.Exit != 0) throw new InvalidOperationException(r.Err.Length > 0 ? r.Err : "Lỗi không rõ");
        return string.Join(" · ", r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
    }
}
