# Đóng góp cho DoDo Launcher

Cảm ơn bạn đã quan tâm. Mã nguồn nằm trong thư mục [`src/`](src) để mọi người đọc và kiểm tra. **Giấy phép chưa được chọn**: cho đến khi có file `LICENSE`, mọi quyền được bảo lưu, bạn được xem nhưng chưa được sao chép hay phân phối lại.

## Báo lỗi

Dùng [mẫu báo lỗi](https://github.com/DoModd/DoDoLauncher/issues/new?template=bug_report.yml) và điền đủ:

- **Phiên bản launcher:** xem trong tab **Cài đặt**, dòng bắt đầu bằng "Bản".
- **Windows 10 hay 11**, và **tab** đang bị lỗi.
- **Các bước tái hiện** lỗi, càng cụ thể càng tốt.
- **Ảnh chụp và nhật ký:** mở **Nhật ký** ở góc dưới bên trái launcher, sao chép nội dung dán vào issue.

Trước khi gửi, hãy xem mục **Xử lý sự cố** trong [README](README.md) và tìm xem đã có issue giống chưa. Xóa tên người dùng Windows khỏi đường dẫn nếu muốn, và **đừng** đăng token hay khóa cá nhân.

## Đề xuất tính năng

Dùng [mẫu đề xuất tính năng](https://github.com/DoModd/DoDoLauncher/issues/new?template=feature_request.yml). Hãy mô tả bất tiện bạn gặp trước, rồi mới đến cách bạn muốn launcher làm. Xem [CHANGELOG.md](CHANGELOG.md) để biết tính năng đã có chưa.

## Đóng góp dịch và giao diện

- **Bản dịch trong game:** do nhóm [SilverPalaceTools](https://silverpalacetools.com/) làm; launcher chỉ chạy app của họ. Lỗi dịch hãy báo cho họ.
- **README và tài liệu:** sửa `README.md` (tiếng Việt) và `README.en.md` (tiếng Anh) rồi gửi Pull Request. Sửa lỗi chính tả, dịch sát hơn hay bổ sung hướng dẫn đều được hoan nghênh.
- **Giao diện launcher:** gửi ý tưởng hoặc ảnh minh họa qua mẫu đề xuất tính năng, chọn khu vực **Giao diện**.

Pull Request vào mã chương trình chưa nhận được cho đến khi có giấy phép.

## Dựng từ mã nguồn

Cần Windows và [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
dotnet build src/DoDoLauncher/DoDoLauncher.csproj -c Release
```

Bộ cài nằm ở `src/DoDoSetup` (.NET Framework 4.8). Mã cục bộ như `Data/` và `Mods/` không bao giờ được đưa lên repo.

## Ghi công

Nếu bạn là tác giả của một thành phần được nhắc trong README và muốn đổi cách ghi công hoặc gỡ nội dung, hãy [mở issue](https://github.com/DoModd/DoDoLauncher/issues/new/choose).