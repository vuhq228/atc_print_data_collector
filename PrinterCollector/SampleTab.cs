using System.Diagnostics;

namespace PrinterCollector;

// Tab 1: In mẫu. Bước 1 chỉ dựng giao diện và chọn thư mục; nạp máy in (bước 2) và in mẫu (bước 3) làm sau.
public class SampleTab : UserControl
{
    readonly TextBox txtA = new() { Dock = DockStyle.Fill };
    readonly TextBox txtB = new() { Dock = DockStyle.Fill };
    readonly Label lblPdfCount = Ui.MakeHint("Chưa chọn thư mục");
    readonly ListView lvPrinters = Ui.MakeList(("Tên máy in", 200), ("Driver", 200), ("Cổng", 240));
    readonly Label lblProgress = new() { Text = "Sẵn sàng", AutoSize = true };
    readonly ProgressBar bar = new() { Dock = DockStyle.Top };
    readonly TextBox log = Ui.MakeLog();
    readonly Button btnStart = Ui.MakeButton("Bắt đầu in mẫu");
    readonly Button btnStop = Ui.MakeButton("Dừng");
    readonly Button btnRefresh = Ui.MakeButton("Làm mới");
    // Chế độ thu: cổng file -> .prn (như cũ), hoặc gói tin USB -> .pcap (máy in cổng USB thật)
    readonly RadioButton rbFile = new() { Text = "Cổng file → .prn", AutoSize = true, Checked = true };
    readonly RadioButton rbUsb = new() { Text = "Gói tin USB → .pcap", AutoSize = true };
    readonly CheckBox chkBin = new() { Text = "Lưu thêm .usbout.bin (dữ liệu gửi ra máy in)", AutoSize = true, Checked = true };
    readonly ComboBox cboPaper = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    readonly Label lblUsbPcap = new() { AutoSize = true };
    readonly Button btnWinget = Ui.MakeButton("Cài USBPcap bằng winget");
    readonly Button btnDownload = Ui.MakeButton("Tải USBPcap");
    readonly Label lblModeHint = Ui.MakeHint("");
    readonly Label lblInstallNote = Ui.MakeHint("Chỉ hiện khi chưa có USBPcap · cần khởi động lại sau khi cài");
    readonly FlowLayoutPanel pnlUsbOptions = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = new Padding(20, 0, 0, 0) };
    readonly Dictionary<string, UsbResolved> usb = new(); // kết quả dò thiết bị USB theo tên máy in (chỉ khi ở chế độ USB)
    static readonly (string Text, string? Value)[] PaperChoices =
    {
        ("Mặc định của driver", null), ("A4 (210 × 297 mm)", "A4"), ("Letter", "letter"), ("A3", "A3"), ("A5", "A5"), ("Legal", "legal"),
    };
    const int MaxParallel = 4; // số máy in in song song; trong mỗi máy in vẫn tuần tự từng file
    const int MaxConsecutiveFail = 2; // lỗi liên tiếp từng này file thì bỏ máy in đó
    bool bulkChecking;
    CancellationTokenSource? cts;

    public SampleTab()
    {
        btnStop.Enabled = false;
        btnStart.Click += async (_, _) => { if (rbUsb.Checked) await StartUsbAsync(); else await StartAsync(); };
        btnStop.Click += (_, _) => StopRun();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.Controls.Add(BuildLeftPanel(), 0, 0);
        top.Controls.Add(BuildPrinterPanel(), 1, 0);

        root.Controls.Add(top, 0, 0);
        root.Controls.Add(BuildProgressPanel(), 0, 1);
        Controls.Add(root);

        lvPrinters.Columns.Add("Thiết bị USB", 0);
        foreach (var c in PaperChoices) cboPaper.Items.Add(c.Text);
        cboPaper.SelectedIndex = 1; // A4
        btnWinget.Click += async (_, _) => await InstallUsbPcapAsync();
        btnDownload.Click += (_, _) => OpenDownloadPage();
        rbUsb.CheckedChanged += async (_, _) =>
        {
            ApplyMode();
            await RefreshPrintersAsync();
        };
        ApplyMode();

        lvPrinters.ItemCheck += OnPrinterItemCheck;
        btnRefresh.Click += async (_, _) => await RefreshPrintersAsync();
        Load += async (_, _) =>
        {
            await CheckPendingRestoreAsync();
            await RefreshPrintersAsync();
        };
    }

    Control BuildLeftPanel()
    {
        var col = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        col.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        col.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        col.Controls.Add(BuildModePanel(), 0, 0);
        col.Controls.Add(BuildSourcePanel(), 0, 1);
        return col;
    }

    GroupBox BuildModePanel()
    {
        var paperRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
        paperRow.Controls.Add(new Label { Text = "Khổ giấy", AutoSize = true, Margin = new Padding(3, 6, 6, 3) });
        paperRow.Controls.Add(cboPaper);

        var installRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
        installRow.Controls.Add(btnWinget);
        installRow.Controls.Add(btnDownload);

        lblUsbPcap.Margin = new Padding(3, 3, 3, 3);
        pnlUsbOptions.Controls.Add(chkBin);
        pnlUsbOptions.Controls.Add(paperRow);
        pnlUsbOptions.Controls.Add(lblUsbPcap);
        pnlUsbOptions.Controls.Add(installRow);
        pnlUsbOptions.Controls.Add(lblInstallNote);

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        static Label Wrapped(Label l) { l.MaximumSize = new Size(320, 0); return l; }
        lblUsbPcap.MaximumSize = new Size(320, 0);
        lblInstallNote.MaximumSize = new Size(320, 0);
        flow.Controls.Add(rbFile);
        flow.Controls.Add(Wrapped(Ui.MakeHint("Đổi cổng tạm sang file. Cho máy một chiều (UFR II, Brother, Epson...).")));
        flow.Controls.Add(rbUsb);
        flow.Controls.Add(Wrapped(Ui.MakeHint("Bắt luồng USB thật bằng USBPcap. Cho máy cần giao tiếp 2 chiều (CAPT...).")));
        flow.Controls.Add(pnlUsbOptions);

        var box = new GroupBox { Text = "Chế độ thu", Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10) };
        box.Controls.Add(flow);
        return box;
    }

    GroupBox BuildSourcePanel()
    {
        var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 7 };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 6; i++) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        g.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var lblA = new Label { Text = "Thư mục PDF mẫu (A)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        g.Controls.Add(lblA, 0, 0);
        g.SetColumnSpan(lblA, 3);
        g.Controls.Add(txtA, 0, 1);
        g.Controls.Add(Ui.MakeButton("Chọn...", (_, _) => PickA()), 1, 1);
        g.Controls.Add(lblPdfCount, 0, 2);
        g.SetColumnSpan(lblPdfCount, 3);

        var lblB = new Label { Text = "Thư mục kết quả (B)", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        g.Controls.Add(lblB, 0, 3);
        g.SetColumnSpan(lblB, 3);
        g.Controls.Add(txtB, 0, 4);
        g.Controls.Add(Ui.MakeButton("Chọn...", (_, _) => PickB()), 1, 4);
        g.Controls.Add(Ui.MakeButton("Mở", (_, _) => OpenB()), 2, 4);
        var hintB = Ui.MakeHint("Mỗi máy in được lưu vào một thư mục con riêng");
        g.Controls.Add(hintB, 0, 5);
        g.SetColumnSpan(hintB, 3);

        var box = new GroupBox { Text = "Nguồn và đích", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(g);
        return box;
    }

    GroupBox BuildPrinterPanel()
    {
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        buttons.Controls.Add(Ui.MakeButton("Chọn tất cả", (_, _) => CheckAll(true)));
        buttons.Controls.Add(Ui.MakeButton("Bỏ chọn", (_, _) => CheckAll(false)));
        buttons.Controls.Add(btnRefresh);

        var hint = lblModeHint;
        hint.MaximumSize = new Size(760, 0);
        hint.Dock = DockStyle.Bottom;

        var box = new GroupBox { Text = "Máy in đã cài trên máy", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(lvPrinters);
        box.Controls.Add(hint);
        box.Controls.Add(buttons);
        return box;
    }

    GroupBox BuildProgressPanel()
    {
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(lblProgress, 0, 0);
        left.Controls.Add(bar, 0, 1);
        left.Controls.Add(log, 0, 2);

        var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true };
        right.Controls.Add(btnStart);
        right.Controls.Add(btnStop);

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(right, 1, 0);

        var box = new GroupBox { Text = "Tiến độ", Dock = DockStyle.Fill, Padding = new Padding(10) };
        box.Controls.Add(row);
        return box;
    }

    void Log(string text) => log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");

    async Task RefreshPrintersAsync()
    {
        btnRefresh.Enabled = false;
        try
        {
            var printers = await PrinterService.ListAsync();
            usb.Clear();
            if (rbUsb.Checked)
            {
                lblProgress.Text = "Đang dò thiết bị USB...";
                foreach (var kv in await UsbCaptureService.ResolveAsync(printers)) usb[kv.Key] = kv.Value;
                lblProgress.Text = "Sẵn sàng";
                UpdateUsbPcapStatus();
            }
            lvPrinters.BeginUpdate();
            lvPrinters.Items.Clear();
            foreach (var pr in printers)
            {
                var usbText = usb.TryGetValue(pr.Name, out var ur) ? ur.Status : "";
                var item = new ListViewItem(new[] { pr.Name, pr.DriverName, pr.PortName, usbText }) { Tag = pr };
                if (!IsSelectable(pr)) item.ForeColor = SystemColors.GrayText;
                lvPrinters.Items.Add(item);
            }
            lvPrinters.EndUpdate();
            var okCount = printers.Count(IsSelectable);
            Log(rbUsb.Checked
                ? $"Đã nạp {printers.Count} máy in, {okCount} máy in ghép được thiết bị USB để bắt gói tin."
                : $"Đã nạp {printers.Count} máy in, {okCount} máy in mẫu được.");
        }
        catch (Exception ex)
        {
            Log("Lỗi nạp danh sách máy in: " + ex.Message);
            lblProgress.Text = "Sẵn sàng";
        }
        finally
        {
            btnRefresh.Enabled = true;
        }
    }

    // Chế độ cổng file: máy in ảo/mạng bị chặn. Chế độ USB: chỉ máy in đã ghép được thiết bị USB.
    bool IsSelectable(PrinterInfo pr) =>
        rbUsb.Checked ? usb.TryGetValue(pr.Name, out var r) && r.Target != null : PrinterService.IsCapturable(pr);

    // Máy in không dùng được ở chế độ hiện tại thì không cho tick, báo trong log.
    void OnPrinterItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (e.NewValue != CheckState.Checked) return;
        if (lvPrinters.Items[e.Index].Tag is PrinterInfo pr && !IsSelectable(pr))
        {
            e.NewValue = CheckState.Unchecked;
            if (bulkChecking) return;
            if (rbUsb.Checked)
                Log($"Không chọn được '{pr.Name}': {(usb.TryGetValue(pr.Name, out var r) ? r.Status : "chưa dò thiết bị USB")}.");
            else
                Log($"Không chọn được '{pr.Name}': máy in ảo/mạng (driver '{pr.DriverName}', cổng '{pr.PortName}') không lấy được dữ liệu PRN.");
        }
    }

    // Hiện/ẩn phần tuỳ chọn USB, đổi chữ gợi ý và nút Bắt đầu theo chế độ.
    void ApplyMode()
    {
        bool u = rbUsb.Checked;
        pnlUsbOptions.Visible = u;
        lvPrinters.Columns[3].Width = u ? 300 : 0;
        btnStart.Text = u ? "Bắt đầu bắt gói tin" : "Bắt đầu in mẫu";
        lblModeHint.Text = u
            ? "Chế độ này KHÔNG đổi cổng máy in: app gửi lệnh in bằng SumatraPDF và bắt gói tin USB của đúng thiết bị máy in bằng USBPcap. Chạy lần lượt từng máy in. Máy in phải đang cắm USB và bật nguồn."
            : "Khi in mẫu, app tạm đổi máy in sang cổng file rồi trả lại cổng cũ. Máy in ảo/mạng (PDF, WSD, IPP...) không in mẫu được.";
        if (u) UpdateUsbPcapStatus();
    }

    void UpdateUsbPcapStatus()
    {
        bool exe = UsbCaptureService.CmdInstalled;
        int hubs = exe ? UsbCaptureService.CountPcapDevices() : 0;
        if (exe && hubs > 0)
        {
            lblUsbPcap.Text = $"● USBPcap đã cài · {hubs} root hub";
            lblUsbPcap.ForeColor = Color.FromArgb(16, 124, 16);
        }
        else if (exe)
        {
            lblUsbPcap.Text = "● USBPcap đã cài nhưng chưa thấy thiết bị bắt gói: hãy khởi động lại Windows";
            lblUsbPcap.ForeColor = Color.DarkOrange;
        }
        else
        {
            lblUsbPcap.Text = "● Chưa cài USBPcap";
            lblUsbPcap.ForeColor = Color.Firebrick;
        }
        btnWinget.Visible = btnDownload.Visible = lblInstallNote.Visible = !exe;
    }

    async Task InstallUsbPcapAsync()
    {
        btnWinget.Enabled = btnDownload.Enabled = false;
        Log("Đang cài USBPcap bằng winget (có thể mất vài chục giây)...");
        try
        {
            var (ok, msg) = await UsbCaptureService.InstallWithWingetAsync();
            Log(msg);
            MessageBox.Show(msg, "Cài USBPcap", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            Log("Lỗi cài USBPcap: " + ex.Message);
        }
        finally
        {
            btnWinget.Enabled = btnDownload.Enabled = true;
            UpdateUsbPcapStatus();
        }
    }

    void OpenDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://desowin.org/usbpcap/") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log("Không mở được trang tải USBPcap: " + ex.Message);
        }
    }

    void CheckAll(bool value)
    {
        bulkChecking = true;
        int skipped = 0;
        foreach (ListViewItem item in lvPrinters.Items)
        {
            item.Checked = value;
            if (value && !item.Checked) skipped++;
        }
        bulkChecking = false;
        if (skipped > 0) Log($"Bỏ qua {skipped} máy in không dùng được ở chế độ này.");
    }

    void SetRunning(bool running)
    {
        btnStart.Enabled = !running;
        btnStop.Enabled = running;
        btnRefresh.Enabled = !running;
        lvPrinters.Enabled = !running;
        txtA.Enabled = txtB.Enabled = !running;
        rbFile.Enabled = rbUsb.Enabled = chkBin.Enabled = cboPaper.Enabled = !running;
    }

    void StopRun()
    {
        if (cts == null) return;
        cts.Cancel();
        btnStop.Enabled = false;
        lblProgress.Text = "Đang dừng...";
    }

    // Lần chạy trước bị tắt giữa chừng: hỏi người dùng có trả máy in về cổng cũ không.
    async Task CheckPendingRestoreAsync()
    {
        var pending = CaptureService.LoadRestore();
        if (pending.Count == 0) return;
        var list = string.Join(Environment.NewLine, pending.Select(x => $"- {x.Printer} (cổng cũ: {x.OriginalPort})"));
        var answer = MessageBox.Show(
            $"Lần chạy trước chưa trả cổng cũ cho các máy in:{Environment.NewLine}{list}{Environment.NewLine}{Environment.NewLine}Khôi phục bây giờ?",
            "Khôi phục cổng máy in", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        foreach (var e in pending)
        {
            try
            {
                await CaptureService.RestoreAsync(e.Printer);
                Log($"{e.Printer}: đã trả về cổng {e.OriginalPort}");
            }
            catch (Exception ex)
            {
                Log($"{e.Printer}: không khôi phục được cổng cũ: {ex.Message}");
            }
        }
    }

    async Task StartAsync()
    {
        var selected = lvPrinters.CheckedItems.Cast<ListViewItem>().Select(i => (PrinterInfo)i.Tag!).ToList();
        var dirA = txtA.Text.Trim();
        var dirB = txtB.Text.Trim();
        var sumatra = Path.Combine(AppContext.BaseDirectory, "SumatraPDF.exe");

        if (selected.Count == 0) { MessageBox.Show("Chưa chọn máy in nào.", "In mẫu"); return; }
        if (!Directory.Exists(dirA)) { MessageBox.Show("Thư mục PDF mẫu (A) không tồn tại.", "In mẫu"); return; }
        if (dirB.Length == 0) { MessageBox.Show("Chưa chọn thư mục kết quả (B).", "In mẫu"); return; }
        if (!File.Exists(sumatra)) { MessageBox.Show("Không thấy SumatraPDF.exe cạnh app:" + Environment.NewLine + sumatra, "In mẫu"); return; }
        var pdfs = Directory.GetFiles(dirA, "*.pdf", SearchOption.TopDirectoryOnly).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (pdfs.Length == 0) { MessageBox.Show("Thư mục A không có file PDF.", "In mẫu"); return; }

        cts = new CancellationTokenSource();
        var ct = cts.Token;
        SetRunning(true);
        bar.Minimum = 0;
        bar.Maximum = selected.Count * pdfs.Length;
        bar.Value = 0;
        int ok = 0, fail = 0, running = 0;
        Log($"Bắt đầu: {selected.Count} máy in x {pdfs.Length} file PDF, song song tối đa {MaxParallel} máy in.");
        void ShowProgress() => lblProgress.Text = $"Đang in {running} máy in song song · xong {bar.Value}/{bar.Maximum} file";

        // Mọi phần tiếp tục sau await chạy trên luồng giao diện nên ok/fail/bar không cần khoá.
        async Task RunPrinterAsync(PrinterInfo pr, SemaphoreSlim gate)
        {
            await gate.WaitAsync(ct);
            running++;
            try
            {
                ShowProgress();
                string capture;
                try
                {
                    capture = await CaptureService.SwitchToCaptureAsync(pr, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log($"{pr.Name}: không đổi được sang cổng file: {ex.Message}");
                    fail += pdfs.Length;
                    bar.Value = Math.Min(bar.Maximum, bar.Value + pdfs.Length);
                    return;
                }

                var outDir = Path.Combine(dirB, CaptureService.SafeName(pr.Name));
                try
                {
                    Directory.CreateDirectory(outDir);
                    int consecutiveFail = 0;
                    for (int i = 0; i < pdfs.Length; i++)
                    {
                        var pdf = pdfs[i];
                        ct.ThrowIfCancellationRequested();
                        var pdfName = Path.GetFileName(pdf);
                        try
                        {
                            var dest = Path.Combine(outDir, Path.GetFileNameWithoutExtension(pdf) + ".prn");
                            var size = await CaptureService.PrintToFileAsync(sumatra, pr.Name, pdf, capture, dest, ct);
                            Log($"{pr.Name}: {pdfName} → {Path.GetFileName(dest)} ({size / 1024} KB) OK");
                            ok++;
                            consecutiveFail = 0;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            Log($"{pr.Name}: {pdfName} LỖI: {ex.Message}");
                            fail++;
                            consecutiveFail++;
                        }
                        bar.Value = Math.Min(bar.Maximum, bar.Value + 1);
                        ShowProgress();
                        if (consecutiveFail >= MaxConsecutiveFail)
                        {
                            int skipped = pdfs.Length - i - 1;
                            if (skipped > 0)
                            {
                                Log($"{pr.Name}: lỗi {MaxConsecutiveFail} file liên tiếp, bỏ qua {skipped} file còn lại.");
                                fail += skipped;
                                bar.Value = Math.Min(bar.Maximum, bar.Value + skipped);
                                ShowProgress();
                            }
                            break;
                        }
                    }
                }
                finally
                {
                    try
                    {
                        await CaptureService.RestoreAsync(pr.Name);
                    }
                    catch (Exception ex)
                    {
                        Log($"{pr.Name}: KHÔNG trả được cổng cũ ({ex.Message}). Mở lại app để khôi phục.");
                    }
                }
            }
            finally
            {
                running--;
                gate.Release();
            }
        }

        try
        {
            using var gate = new SemaphoreSlim(MaxParallel);
            await Task.WhenAll(selected.Select(pr => RunPrinterAsync(pr, gate)));
            Log($"Xong: {ok} file thành công, {fail} lỗi.");
        }
        catch (OperationCanceledException)
        {
            Log($"Đã dừng. Thành công {ok}, lỗi {fail}.");
        }
        finally
        {
            lblProgress.Text = "Sẵn sàng";
            cts.Dispose();
            cts = null;
            SetRunning(false);
        }
    }

    // Chế độ gói tin USB: chạy tuần tự từng máy in (chung bộ lọc USBPcap), mỗi PDF một file .pcap (+ .usbout.bin).
    async Task StartUsbAsync()
    {
        var selected = lvPrinters.CheckedItems.Cast<ListViewItem>().Select(i => (PrinterInfo)i.Tag!).ToList();
        var dirA = txtA.Text.Trim();
        var dirB = txtB.Text.Trim();
        var sumatra = Path.Combine(AppContext.BaseDirectory, "SumatraPDF.exe");

        if (selected.Count == 0) { MessageBox.Show("Chưa chọn máy in nào.", "Bắt gói tin"); return; }
        if (!Directory.Exists(dirA)) { MessageBox.Show("Thư mục PDF mẫu (A) không tồn tại.", "Bắt gói tin"); return; }
        if (dirB.Length == 0) { MessageBox.Show("Chưa chọn thư mục kết quả (B).", "Bắt gói tin"); return; }
        if (!File.Exists(sumatra)) { MessageBox.Show("Không thấy SumatraPDF.exe cạnh app:" + Environment.NewLine + sumatra, "Bắt gói tin"); return; }
        if (!UsbCaptureService.CmdInstalled)
        {
            MessageBox.Show("Chưa cài USBPcap. Dùng nút \"Cài USBPcap bằng winget\" hoặc \"Tải USBPcap\", rồi khởi động lại Windows.", "Bắt gói tin");
            return;
        }
        if (UsbCaptureService.CountPcapDevices() == 0)
        {
            MessageBox.Show("USBPcap đã cài nhưng chưa thấy thiết bị bắt gói (\\\\.\\USBPcapN). Hãy khởi động lại Windows.", "Bắt gói tin");
            return;
        }
        var pdfs = Directory.GetFiles(dirA, "*.pdf", SearchOption.TopDirectoryOnly).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (pdfs.Length == 0) { MessageBox.Show("Thư mục A không có file PDF.", "Bắt gói tin"); return; }

        var paper = PaperChoices[Math.Max(0, cboPaper.SelectedIndex)].Value;
        bool writeBin = chkBin.Checked;
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        SetRunning(true);
        bar.Minimum = 0;
        bar.Maximum = selected.Count * pdfs.Length;
        bar.Value = 0;
        int ok = 0, fail = 0;
        try
        {
            lblProgress.Text = "Đang dò thiết bị USB...";
            var resolved = await UsbCaptureService.ResolveAsync(selected, ct); // dò lại: địa chỉ USB đổi khi rút/cắm
            Log($"Bắt đầu (USB/PCAP): {selected.Count} máy in x {pdfs.Length} file PDF, lần lượt từng máy in, khổ giấy: {paper ?? "mặc định của driver"}.");

            foreach (var pr in selected)
            {
                ct.ThrowIfCancellationRequested();
                if (!resolved.TryGetValue(pr.Name, out var rs) || rs.Target == null)
                {
                    Log($"{pr.Name}: bỏ qua, không ghép được thiết bị USB ({(rs?.Status ?? "không rõ")}).");
                    fail += pdfs.Length;
                    bar.Value = Math.Min(bar.Maximum, bar.Value + pdfs.Length);
                    continue;
                }
                var target = rs.Target;
                var outDir = Path.Combine(dirB, CaptureService.SafeName(pr.Name));
                Directory.CreateDirectory(outDir);
                Log($"{pr.Name}: {rs.Status}");
                int consecutiveFail = 0;
                for (int i = 0; i < pdfs.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var pdf = pdfs[i];
                    var pdfName = Path.GetFileName(pdf);
                    lblProgress.Text = $"{pr.Name} · {pdfName} · đang bắt gói tin USB · xong {bar.Value}/{bar.Maximum} file";
                    try
                    {
                        var dest = Path.Combine(outDir, Path.GetFileNameWithoutExtension(pdf) + ".pcap");
                        var res = await UsbCaptureService.CaptureOneAsync(sumatra, pr.Name, pdf, target, paper, dest, writeBin, ct);
                        Log($"{pr.Name}: {pdfName} → {Path.GetFileName(dest)} ({res.PcapBytes / 1024} KB, {res.Packets} gói, gửi ra máy in {res.OutBytes} byte, dữ liệu in {res.ActivityBytes} byte) OK");
                        ok++;
                        consecutiveFail = 0;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log($"{pr.Name}: {pdfName} LỖI: {ex.Message}");
                        fail++;
                        consecutiveFail++;
                    }
                    bar.Value = Math.Min(bar.Maximum, bar.Value + 1);
                    if (consecutiveFail >= MaxConsecutiveFail)
                    {
                        int skipped = pdfs.Length - i - 1;
                        if (skipped > 0)
                        {
                            Log($"{pr.Name}: lỗi {MaxConsecutiveFail} file liên tiếp, bỏ qua {skipped} file còn lại.");
                            fail += skipped;
                            bar.Value = Math.Min(bar.Maximum, bar.Value + skipped);
                        }
                        break;
                    }
                }
            }
            Log($"Xong: {ok} file thành công, {fail} lỗi.");
        }
        catch (OperationCanceledException)
        {
            Log($"Đã dừng. Thành công {ok}, lỗi {fail}.");
        }
        catch (Exception ex)
        {
            Log("Lỗi: " + ex.Message);
        }
        finally
        {
            lblProgress.Text = "Sẵn sàng";
            cts?.Dispose();
            cts = null;
            SetRunning(false);
        }
    }

    void PickA()
    {
        var p = Ui.PickFolder(this, txtA.Text);
        if (p == null) return;
        txtA.Text = p;
        lblPdfCount.Text = $"Tìm thấy {Directory.GetFiles(p, "*.pdf", SearchOption.TopDirectoryOnly).Length} file PDF";
    }

    void PickB()
    {
        var p = Ui.PickFolder(this, txtB.Text);
        if (p != null) txtB.Text = p;
    }

    void OpenB()
    {
        if (Directory.Exists(txtB.Text)) Process.Start("explorer.exe", txtB.Text);
    }
}
