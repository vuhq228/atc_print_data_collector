# Phần mềm bên thứ ba

Mã nguồn của ATC Printer Collector dùng giấy phép Apache-2.0 (file `LICENSE`). Repo này **không** chứa file của các phần mềm dưới đây. Nếu bạn tự build bản 1 file exe (xem README) thì exe sẽ nhúng chúng; khi phân phối exe đó phải giữ thông báo này và cho người nhận biết nơi lấy mã nguồn.

App chạy các chương trình này như **tiến trình riêng** (không liên kết vào mã của app).

## SumatraPDF (`SumatraPDF.exe`)

- Dùng để in file PDF ra máy in bằng dòng lệnh (`-print-to`).
- Giấy phép: GNU GPL v3, kèm một số thành phần giấy phép khác (xem tệp giấy phép trong mã nguồn).
- Bản đã thử: 3.6.1 (64-bit).
- Mã nguồn và giấy phép: https://github.com/sumatrapdfreader/sumatrapdf
- Trang chủ: https://www.sumatrapdfreader.org/

## 7-Zip (`7z.exe`, `7z.dll`)

- Dùng để giải nén `.zip`, `.rar`, `.7z`, `.cab` và `.exe` tự giải nén khi quét file `.inf`.
- Giấy phép: GNU LGPL, kèm hạn chế unRAR đối với mã giải nén RAR (không được dùng mã đó để tạo lại thuật toán nén RAR).
- Bản đã thử: 26.05 (64-bit).
- Mã nguồn và giấy phép: https://www.7-zip.org/ và https://github.com/ip7z/7zip
- Bản quyền: Igor Pavlov. Văn bản giấy phép gốc đi kèm: [`licenses/7-Zip-License.txt`](licenses/7-Zip-License.txt) (bản 7-Zip 26.05; 7z.dll gồm LGPL, LGPL kèm hạn chế unRAR, BSD 3-clause và BSD 2-clause).

## USBPcap (không kèm, chỉ gọi nếu máy đã cài)

- Dùng ở chế độ Gói tin USB. App không chứa và không phân phối USBPcap, chỉ gọi `USBPcapCMD.exe` đã cài trên máy.
- Giấy phép: GNU GPL (xem kho mã nguồn của dự án).
- Mã nguồn: https://github.com/desowin/usbpcap

## Văn bản giấy phép đầy đủ

- 7-Zip: có trong `licenses/7-Zip-License.txt`.
- SumatraPDF: chưa kèm bản sao; xem tệp `COPYING` trong kho mã nguồn https://github.com/sumatrapdfreader/sumatrapdf (sẽ bổ sung vào `licenses/` khi có).

Khi phát hành file exe có nhúng SumatraPDF và 7-Zip, hãy kèm thư mục `licenses/` cạnh file exe.
