# Bộ PDF bắt gói USB để giải mã máy in phun màu

## 1. Trước khi bắt
- Driver chính hãng của đúng model. Ghi lại: model, VID:PID, phiên bản driver.
- Cố định cho cả bộ chính: giấy thường, chất lượng Chuẩn (Standard), Màu, không viền TẮT, 2 mặt TẮT, tắt tiết kiệm mực.
- Nếu driver có "tự chỉnh màu / photo enhance / high speed (2 chiều)": tắt, ghi lại.
- In đúng 100% (Actual size / noscale). Khổ trong driver phải trùng khổ PDF.
- Rút/cắm lại hoặc bật máy in KHI ĐANG BẮT một lần (lấy descriptor và Device ID): lưu thành 00_plug.pcap.

## 2. Bắt gói (mỗi PDF một file .pcap)
    USBPcapCMD.exe -d \\.\USBPcapN --devices <dia chi> --inject-descriptors -s 16777216 -b 134217728 -o 11_block_C.pcap
Cần -s lớn: snaplen mặc định ~65535 byte từng làm cụt transfer (ghi chú capture HP M402dn).
SumatraPDF: -print-to "<may in>" -print-settings "noscale,color,paper=A4" -silent file.pdf
Đợi máy in ra hết giấy rồi mới dừng bắt. Giữ tờ in, ghi tên file lên mặt sau.

## 3. Thứ tự in
Đợt 1 (bắt buộc): A4/01-05, 10-18. In lại 02 và 11 thêm một lần (tên _lan2) để thấy phần thay đổi theo job.
Gửi đợt 1 để giải mã khung lệnh trước, rồi mới in tiếp (đỡ tốn mực nếu cấu hình sai).
Đợt 2: A4/19-21, 30-36, 40-42, 50.
Đợt 3: các thư mục A5, Letter, 4x6 (chọn đúng khổ trong driver).
A4/51 chỉ in khi bật Borderless.

## 4. Biến thể thiết lập driver (chỉ đổi MỘT thứ mỗi lần)
Dùng 2 file 05_geometry và 18_patches_KCMYRGB; đặt tên <file>__<thietlap>.pcap:
grayscale, draft, high, giay_anh_bong, borderless, 2_ban_sao (tick collate và không).

## 5. Lưu ý khi giải mã
- Toạ độ trong PDF tính từ góc trên-trái (mm). Đổi ra điểm: mm / 25.4 x dpi (dpi thường 300, 360, 600, 720). Toạ độ trong luồng còn trừ lề phần cứng.
- Màu trong PDF là RGB. Driver tự tách mực, nên "C thuần" (0,255,255) có thể lẫn vài giọt mực khác.
- Ảnh trong 34/35 bị driver lấy mẫu lại nếu dpi in khác 600/300: không coi là khớp 1:1.
- Danh sách file và mục đích: manifest.csv.
