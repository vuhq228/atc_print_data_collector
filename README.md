# ATC Printer Collector

Ứng dụng Windows (C# WinForms, .NET 8) của ATC để **thu dữ liệu in thật** từ các máy in đã cài driver trên PC, phục vụ phân tích định dạng (PRN, luồng USB CAPT...). Có 3 tab đã hoàn thành và dùng được:

1. **In mẫu**: in lần lượt các file PDF mẫu (thư mục A) tới từng máy in được tick, lưu kết quả vào thư mục B theo tên máy in.
2. **Cài máy in**: quét thư mục driver (gồm thư mục con, `.zip`, `.rar`, `.exe` tự giải nén) để tìm file `.inf` máy in, rồi cài hàng loạt với cổng file.
3. **Gỡ máy in**: chọn nhiều máy in và gỡ một loạt (kèm tuỳ chọn xoá job chờ, gỡ cổng file của app, gỡ driver).

> Trạng thái: In mẫu (cổng file), Quét inf, Cài máy in, icon và màu nút ATC đã build và chạy đúng trên máy thật. Chế độ **Gói tin USB** (USBPcap) đã build nhưng **chưa kiểm chứng với máy in thật**. Tab **Gỡ máy in** đã build và thử ổn. Chi tiết xem `docs/DESIGN.md`.

## Yêu cầu

- Windows 10/11, **chạy bằng quyền Administrator** (app tự yêu cầu qua manifest).
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) để build.
- 3 file công cụ ngoài, tải về và đặt **cạnh `PrinterCollector.csproj`** (không kèm trong repo; `.csproj` tự copy sang thư mục chạy):
  - `SumatraPDF.exe` (bản 64-bit, đã thử 3.6.1): https://www.sumatrapdfreader.org/
  - `7z.exe` và `7z.dll` (7-Zip 64-bit, đã thử 26.05): https://www.7-zip.org/ (không dùng `7-zip.dll`, đó là phần mở rộng menu chuột phải)
- Chế độ Gói tin USB cần thêm [USBPcap](https://desowin.org/usbpcap/) (có sẵn nếu đã cài Wireshark); sau khi cài cần khởi động lại Windows.

## Build và chạy

```powershell
cd PrinterCollector
dotnet build -c Release
# Mở terminal "Run as administrator", rồi chạy:
.\bin\Release\net8.0-windows\PrinterCollector.exe
```

### Đóng gói 1 file exe (portable)

Cần máy đích có [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0). Với `SumatraPDF.exe`, `7z.exe`, `7z.dll` đã đặt cạnh `PrinterCollector.csproj`:

```powershell
cd PrinterCollector
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
# Kết quả: bin\Release\net8.0-windows\win-x64\publish\PrinterCollector.exe
```

Ba file công cụ được nhúng vào exe và giải ra `%TEMP%\PrinterCollector\bin` khi chạy. Nếu phát hành exe này, hãy kèm [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) (giấy phép SumatraPDF và 7-Zip).

## Hướng dẫn sử dụng

### Tab 1 · In mẫu

![Tab In mẫu](docs/images/tab1-in-mau.png)

Chế độ **Gói tin USB** (có tick `.usbout.bin`, khổ giấy, trạng thái USBPcap):

![Tab In mẫu, chế độ Gói tin USB](docs/images/tab1-goi-tin-usb.png)

1. Chọn **Thư mục PDF mẫu (A)** và **Thư mục kết quả (B)**.
2. Bấm **Làm mới** để nạp danh sách máy in, tick các máy in cần thu.
3. Chọn **Chế độ thu**:
   - **Cổng file → .prn**: app tạm đổi cổng của máy in sang file `C:\PrnCapture\<tên máy in>.prn`, in từng PDF, đổi tên file thành `B\<tên máy in>\<tên pdf>.prn`, rồi **trả lại cổng cũ**. Chạy song song tối đa 4 máy in, tuần tự từng file trong mỗi máy. Phù hợp máy in một chiều (UFR II, Brother, Epson, HP...).
   - **Gói tin USB → .pcap**: không đổi cổng; app bắt luồng USB của **đúng thiết bị máy in** bằng USBPcap và lưu `B\<tên máy in>\<tên pdf>.pcap` (tuỳ chọn thêm `.usbout.bin` = dữ liệu bulk OUT). Dành cho máy cần giao tiếp 2 chiều (Canon CAPT...). Chọn **khổ giấy** (mặc định A4) để tránh lỗi sai khổ giấy. Chạy tuần tự từng máy in; máy in phải đang cắm USB và bật nguồn. Nếu chưa có USBPcap, app hiện nút **Cài USBPcap bằng winget** và **Tải USBPcap**.
4. Bấm **Bắt đầu**. **Dừng** huỷ ngay và trả cổng cũ. Máy in lỗi 2 file liên tiếp thì bị bỏ qua.

Máy in ảo (Print to PDF, XPS, OneNote, WSD, IPP Class Driver...) bị xám vì không có dữ liệu riêng của máy in.

### Tab 2 · Cài máy in

![Tab Cài máy in](docs/images/tab2-cai-may-in.png)

1. Chọn **Thư mục chứa driver (C)**, bật các tuỳ chọn quét thư mục con / mở `.zip` `.rar` / mở `.exe` tự giải nén, bấm **Quét**.
2. Lọc theo tên hoặc hãng, tick các model cần cài (chỉ hiện model hợp kiến trúc máy đang chạy).
3. Bấm **Cài N máy in đã chọn**. Với mỗi model app chạy `pnputil /add-driver <inf> /install`, `Add-PrinterDriver`, tạo cổng file `C:\PrnCapture\<model>.prn` và `Add-Printer`.

### Tab 3 · Gỡ máy in

1. Lọc, tick các máy in cần gỡ (máy in hệ thống như Print to PDF bị xám). Nút **Chỉ máy in cổng file của app** lọc các máy do Tab 2 cài.
2. Chọn tuỳ chọn: xoá job chờ (mặc định bật), gỡ cổng file `C:\PrnCapture\*.prn` của app (mặc định bật), gỡ driver nếu không còn máy in nào dùng (mặc định tắt vì driver hay dùng chung). Cổng USB, 9100... không bị xoá.
3. Bấm **Gỡ N máy in đã chọn**, xác nhận danh sách. Không hoàn tác được.

## An toàn và quyền riêng tư

- Cổng gốc của máy in được ghi vào `C:\PrnCapture\_restore_<tên máy in>.json` trước khi đổi; nếu app bị tắt giữa chừng, lần mở sau sẽ hỏi khôi phục.
- Chế độ USB chỉ bắt thiết bị máy in (`--devices <địa chỉ>`), **không** dùng `-A` (bắt mọi thiết bị, có thể bắt cả bàn phím) và không bắt thiết bị khác.
- File giải nén tạm ở `%TEMP%\PrinterCollector` bị xoá khi đóng app.

## Cấu trúc mã

| File | Vai trò |
|---|---|
| `Program.cs`, `MainForm.cs`, `Ui.cs` | Khởi động, cửa sổ + tab, control dùng chung (nút màu ATC `#00804a`, Dừng/Gỡ `#c62828`) |
| `SampleTab.cs` | Tab 1 |
| `Printers.cs`, `Capture.cs` | Liệt kê máy in, đổi cổng tạm, in bằng SumatraPDF, đổi tên/khôi phục |
| `UsbCapture.cs` | Chế độ USB: ghép máy in → thiết bị USB → USBPcapN, bắt pcap, đọc pcap |
| `InstallTab.cs`, `Install.cs`, `Scan.cs` | Tab 2: quét inf (7z), parser inf, cài driver/máy in |
| `RemoveTab.cs` | Tab 3: gỡ máy in, cổng file, driver |
| `Bundled.cs` | Tìm/giải 3 file công cụ nhúng trong bản 1 file exe |

## Bộ dữ liệu phụ: test máy in phun màu

[`test-data/inkjet-color/`](test-data/inkjet-color/) gồm 35 file PDF để bắt gói USB (USBPcap), phục vụ giải mã ngôn ngữ in của máy in phun màu:

- `A4/`: khung và toạ độ, kênh mực và màu, đường nét và nén, chữ, nhiều trang, ảnh.
- `A5/`, `Letter/`, `4x6/`: xác định mã khổ giấy.
- [`HUONG_DAN.md`](test-data/inkjet-color/HUONG_DAN.md): thiết lập driver, lệnh bắt gói, thứ tự in.
- `manifest.csv`: nội dung và mục đích từng file.

Bộ này chưa in thử trên máy thật. Khi bắt gói, làm theo `HUONG_DAN.md` (cần `-s` lớn cho USBPcapCMD và `noscale` cho SumatraPDF); chế độ Gói tin USB của app hiện chưa truyền hai tuỳ chọn này.

## Giới hạn đã biết

- Canon CAPT (LBP2900, LBP6200...) không ghi được dữ liệu trang qua cổng file; dùng chế độ Gói tin USB.
- Brother có thể cho file 0 KB với trang trắng (driver bỏ trang).
- Chưa kiểm chứng: USBPcapCMD khoá file khi đang ghi, ghép máy in sau hub USB ngoài, `paper=A4` với driver CAPT, cài USBPcap im lặng từ app.

## Giấy phép

Mã nguồn app: Apache-2.0 (xem `LICENSE`). Phần mềm bên thứ ba (SumatraPDF, 7-Zip) có giấy phép riêng, xem [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
