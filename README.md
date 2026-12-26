# DoDo Launcher

Launcher tất cả trong một cho **Silver Palace** (PC): quản lý mod, Việt hóa, đồ họa và addon trong một cửa sổ. Giao diện tiếng Việt.

## Tải về

| Bản | Dành cho | Link |
|---|---|---|
| Bộ cài | Đa số người dùng | [DoDoLauncher-Setup-x64.exe](https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Setup-x64.exe) |
| Portable | Giải nén rồi chạy | [DoDoLauncher-Portable-x64.zip](https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Portable-x64.zip) |

[Xem tất cả bản phát hành](https://github.com/DoModd/DoDoLauncher/releases)

**Yêu cầu:** Windows 10 hoặc 11 (64-bit), đã cài Silver Palace bản PC. Không cần cài thêm .NET cho launcher. Launcher chạy với quyền quản trị.

## Cài đặt

1. Tải bộ cài và chạy. File chưa ký số nên SmartScreen có thể cảnh báo: chọn **More info**, rồi **Run anyway**.
2. Mở launcher, vào **Cài đặt** và chọn thư mục game (thư mục chứa `SilverPalaceClient.exe`).
3. Kéo mod vào hoặc bấm **Import**, bật mod cần dùng, rồi bấm **Chơi**.

Dùng bản portable thì phải **giải nén trước**. Launcher không chạy trực tiếp từ trong file zip.

## Tính năng

**Mod**
- Nhập, bật, tắt, đổi tên, chia nhóm, gán nhân vật, ghi chú, chọn nhiều mod cùng lúc.
- Preset, chế độ một mod cho mỗi nhân vật, cảnh báo mod trùng, đè nhau hoặc lỗi file.
- Bật, tắt mod khi game đang chạy, sau đó bấm phím hot reload của loader trong game.
- Sửa phím cho các bảng trong game có lưu phím ra file (Snow, Camera+, HUD, FreeCam).

**GameBanana**
- Duyệt, tìm và cài mod ngay trong launcher.
- Kiểm tra bản mới của mod đã cài. Tải lớn chia nhiều máy chủ, có kiểm MD5.

**Đồ họa**
- DLSS5 (Neural Rendering), Frame Gen và các cấu hình sẵn.
- Bộ filter ReShade, có ảnh xem trước và so sánh.

**Việt hóa**
- Chạy nguyên app SilverPalaceTools Việt Hóa bên trong launcher.
- Tự cập nhật app và bản dịch.

**Khác**
- Addon Manager, module `.asi`, mod Lua UE4SS, FreeCam.
- Xem ảnh chụp, trang quản lý tải xuống có tạm dừng và tải tiếp.
- Launcher tự cập nhật khi có bản mới.

## Dữ liệu nằm ở đâu

`Data\` (cài đặt, tài nguyên) và `Mods\` (mod của bạn) nằm cạnh `DoDoLauncher.exe`. Thư mục mod trong game chỉ là liên kết trỏ về `Mods\`, nên **đừng xóa thư mục launcher** khi chưa trả mod về (**Cài đặt**, mục thư mục mod).

## Xử lý sự cố

| Hiện tượng | Cách xử lý |
|---|---|
| Lỗi `The specified data could not be decrypted` khi tải | Dữ liệu bị hỏng trên đường truyền. Thử bật [Cloudflare WARP](https://one.one.one.one/), đổi mạng, cắm dây, hoặc cập nhật driver card mạng |
| Không cập nhật hay gỡ được bản Việt hóa | Thoát game trước |
| Tab Việt hóa trống | Bấm **Khởi động lại app Việt hóa** |
| Mod không nạp | Đổi **Loader mod** trong **Cài đặt**, hoặc bấm **Gỡ loader** rồi **Chơi** lại |
| Bản Việt hóa báo lệch phiên bản | Game mới hơn bản dịch. Chờ nhóm dịch cập nhật |

## Lưu ý

Dùng mod và công cụ can thiệp vào game có thể khiến tài khoản bị khóa. Bạn tự chịu trách nhiệm khi dùng.

## Nguồn và ghi công

DoDo Launcher là dự án cộng đồng, **không thuộc** và không được bảo trợ bởi nhà phát hành Silver Palace hay các nhóm dưới đây. Bản quyền của từng thành phần thuộc về tác giả của nó.

| Nguồn | Dùng cho |
|---|---|
| [SilverPalaceTools](https://silverpalacetools.com) | App và bản dịch Việt hóa |
| [Aurora](https://getaurora.moe) ([tài liệu](https://docs.getaurora.moe)) | Loader mod và danh sách addon; tham khảo tính năng |
| [SilverPalaceToolbox](https://dl.modulus.top/releases/silverpalace-toolbox/) | Gói tài nguyên đồ họa; tham khảo tính năng |
| ARG Mod Manager | Tham khảo giao diện và cách quản lý mod |
| [GameBanana](https://gamebanana.com) | Mod và thông tin mod |
| [ReShade](https://reshade.me) | Filter hình ảnh |
| [7-Zip](https://www.7-zip.org) | Giải nén |
| [Inter](https://rsms.me/inter/) (SIL OFL) | Phông chữ |

Tác giả của một thành phần muốn đổi cách ghi công hoặc gỡ nội dung, hãy mở [issue](https://github.com/DoModd/DoDoLauncher/issues).
