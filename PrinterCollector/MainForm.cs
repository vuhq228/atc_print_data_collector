namespace PrinterCollector;

public class MainForm : Form
{
    public MainForm()
    {
        Text = "ATC Printer Collector";
        ClientSize = new Size(1040, 690);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9F);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); // icon lấy từ app.ico gắn vào exe

        var tab1 = new TabPage("1 · In mẫu") { Padding = new Padding(8) };
        tab1.Controls.Add(new SampleTab { Dock = DockStyle.Fill });

        var tab2 = new TabPage("2 · Cài máy in") { Padding = new Padding(8) };
        tab2.Controls.Add(new InstallTab { Dock = DockStyle.Fill });

        var tab3 = new TabPage("3 · Gỡ máy in") { Padding = new Padding(8) };
        tab3.Controls.Add(new RemoveTab { Dock = DockStyle.Fill });

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(16, 6) };
        tabs.TabPages.Add(tab1);
        tabs.TabPages.Add(tab2);
        tabs.TabPages.Add(tab3);

        var status = new StatusStrip();
        status.Items.Add(new ToolStripStatusLabel("Sẵn sàng") { Spring = true, TextAlign = ContentAlignment.MiddleLeft });
        status.Items.Add(new ToolStripStatusLabel("Chạy với quyền Administrator"));

        Controls.Add(tabs);
        Controls.Add(status);

        FormClosed += (_, _) => Scanner.CleanTemp();
    }
}
