# Lịch sử thay đổi

Mọi thay đổi đáng chú ý của **DoDo Launcher** được ghi ở đây. Định dạng theo [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), đánh số phiên bản theo [SemVer](https://semver.org/): `1.0.1` cho bản vá lỗi, `1.1.0` cho tính năng mới, `2.0.0` cho thay đổi lớn.

Các bản đánh số theo ngày giờ trước `1.0.0` xem ở trang [Releases](https://github.com/DoModd/DoDoLauncher/releases).

## [1.1.1] - 2026-12-30

### Sửa lỗi

- Hộp chọn ngôn ngữ được thiết kế lại theo giao diện Monochrome Premium v3: nền tối (#0A0A0C / #0F0F0F), viền trắng opacity 0.12, góc bo tròn 16px, header gồm logo D và nút đóng ×, typography Inter / Be Vietnam Pro / Segoe UI Variable.
- Ngôn ngữ mặc định luôn là English (không nhận diện theo ngôn ngữ Windows của máy); thứ tự nút: Tự động (Windows: en), English, Tiếng Việt.
- Sau khi chọn ngôn ngữ, launcher mở cửa sổ chính ngay (trước đó cửa sổ chính không mở).

### Cải tiến

- Thêm LICENSE MIT và liên kết trong README, README.en và CONTRIBUTING.

## [1.1.0] - 2026-12-30

### Cải tiến

- Chọn ngôn ngữ ngay lần mở đầu tiên: launcher tự nhận diện ngôn ngữ hiển thị của Windows (tiếng Anh → English, còn lại → Tiếng Việt) và hỏi bằng hộp chọn song ngữ; đổi lại bất cứ lúc nào ở tab **Cài đặt** (Tự động / Tiếng Việt / English), áp dụng ngay không cần khởi động lại.
- Giao diện tiếng Anh đầy đủ cho toàn bộ tab và thông báo; bộ cài cũng tự nhận diện ngôn ngữ máy khi cài.

## [1.0.1] - 2026-12-30

### Sửa lỗi

- Cập nhật app Việt hóa không còn làm cửa sổ app bung ra ngoài launcher: app được đưa vào tab Việt hóa ngay khi mở, và không còn bị đóng mỗi khi bạn rời tab.
- Sau khi đóng launcher của game mà chưa vào game, DoDo Launcher tự bỏ chờ thay vì treo tới 15 phút. Nút **Chơi** đổi thành **Hủy chờ** để hủy bất cứ lúc nào.
- Loader theo Aurora mới nhất (`v2.4.2`): thêm 2 wrapper `dwmapi.dll` (Fallback) và `xinput1_4.dll` (Legacy) vào danh sách tải và chọn trong tab Cài đặt, bên cạnh 3 wrapper cũ.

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