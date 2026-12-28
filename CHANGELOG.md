# Lịch sử thay đổi

Mọi thay đổi đáng chú ý của **DoDo Launcher** được ghi ở đây. Định dạng theo [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), đánh số phiên bản theo [SemVer](https://semver.org/): `1.0.1` cho bản vá lỗi, `1.1.0` cho tính năng mới, `2.0.0` cho thay đổi lớn.

Các bản đánh số theo ngày giờ trước `1.0.0` xem ở trang [Releases](https://github.com/DoModd/DoDoLauncher/releases).

## [Chưa phát hành]

Chưa có thay đổi nào.

## [1.0.0] - 2026-12-28

### Sửa lỗi

- Sửa 26 lỗi sau đợt kiểm tra, trong đó:
  - Mod `.pak` lẻ giữ ghi chú khi bật/tắt.
  - Cài lại DLSS5 không còn làm mất `ReShade.ini`.
  - Chuyển mod khác ổ đĩa có hoàn tác khi đứt giữa chừng.
  - Cập nhật mod từ GameBanana giữ nguyên trạng thái.
  - Hỗ trợ thêm addon `.7z` và `.rar`.
- Sửa lỗi văng khi hiện tooltip sau khi thay file exe.

### Cải tiến

- Tải file lớn nối lại tốt hơn trên mạng chập chờn.
- Đánh số phiên bản theo SemVer, bắt đầu từ `1.0.0`. Bản dùng số kiểu ngày giờ cũ vẫn tự cập nhật lên bản này bình thường.

### Bảo mật

- Kiểm tra SHA-256 cho 7-Zip tải về.
- App Việt hóa hỏi xác nhận trước khi cài bản mới.

[Chưa phát hành]: https://github.com/DoModd/DoDoLauncher/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/DoModd/DoDoLauncher/releases/tag/v1.0.0