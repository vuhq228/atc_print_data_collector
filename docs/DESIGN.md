# Ghi chú thiết kế và kết quả thử

Bản rút gọn các quyết định kỹ thuật (nhật ký đầy đủ nằm trong tài liệu dự án ESP32 Airprint).

## In ra file (.prn)
- PDF được in bằng `SumatraPDF -print-to "<máy in>" -silent <pdf>`.
- Windows không có cổng `PRINTTOFILE:`; `PORTPROMPT:` hiện hộp thoại mỗi job. Giải pháp: **Local Port tên là đường dẫn file** `C:\PrnCapture\<máy in>.prn`, đổi bằng `Set-Printer -PortName`, rồi trả cổng cũ.
- Job xong khi hàng đợi (`Get-PrintJob`) trống và file cổng ổn định; tối đa 120 giây/file.
- Đã thử: Canon G1010 12/12 file OK (~10 s/file); 4 máy in song song OK; Dừng khôi phục đúng cổng. Canon CAPT (LBP2900/LBP6200) lỗi "không nhận được dữ liệu in" qua cổng file.

## Cài máy in
- `Add-PrinterDriver -InfPath` không đủ với inf mới: phải `pnputil /add-driver <inf> /install` trước, rồi `Add-PrinterDriver -Name <model>`, `Add-PrinterPort`, `Add-Printer`.
- Quét inf: 100 file inf / 1.366 model trong ~16 s; chỉ lấy inf Class=Printer, model theo decoration NTamd64/NTx86/NTarm64.
- Chưa thử: `.rar` và `.exe` tự giải nén.

## Bắt gói tin USB (USBPcap)
- `USBPcapCMD.exe` cần driver lọc kernel của USBPcap (bộ cài, thường khởi động lại); chạy nền, **chỉ `taskkill /F` mới dừng được**; file pcap vẫn đọc được đủ.
- `--devices` nhận **địa chỉ USB**, không phải số cổng vật lý.
- Ghép máy in → thiết bị: `Get-Printer` PortName `USBxxx` → thiết bị `USBPRINT` (InstanceId kết thúc `&USBxxx`) → thiết bị cha `USB\VID_xxxx&PID_xxxx` (lấy cha thêm nếu là `&MI_xx`) → số cổng + hub → SetupAPI hub (IOCTL `0x220408`, `0x220448`) lấy địa chỉ → `IOCTL_USBPCAP_GET_HUB_SYMLINK` (`0x22200C`, cần Administrator) cho số `USBPcapN`. Thứ tự hub của SetupAPI không trùng số USBPcapN.
- Canon CAPT hỏi trạng thái liên tục (~8 lần/s, gói OUT 4 byte `A8A00400`/`A4A00400`), nên "hết hoạt động" = hàng đợi trống và ≥3 s không có gói OUT > 8 byte. Thất bại nếu dữ liệu OUT lớn < 2048 byte hoặc job lỗi.
- Mẫu LBP6200 đã bắt được chuỗi lệnh cấu hình job; chưa có mẫu chứa dữ liệu trang (job bị huỷ do sai khổ giấy).

## Giao diện
- UI dựng bằng code (TableLayoutPanel), không dùng Designer. Nút màu ATC xanh `#00804a`, Dừng/Gỡ đỏ `#c62828`, đồng bộ app ATC ESP32 Flash Tool.
- Tab 3 "Gỡ máy in" (chọn và gỡ hàng loạt: `Remove-PrintJob`, `Remove-Printer`, `Remove-PrinterPort` chỉ cổng file `C:\PrnCapture`, `Remove-PrinterDriver` tuỳ chọn) mới có mockup.
