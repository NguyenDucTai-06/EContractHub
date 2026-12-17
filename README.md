# E-Contract Hub

Hệ thống Quản lý & Ký kết Hợp đồng Điện tử ứng dụng **XML-First** (.NET 10, ASP.NET Core MVC + Web API, SQL Server, EF Core, XSD, XPath, XSLT, W3C XMLDSig RSA-SHA256, RSS 2.0).

## Hướng dẫn cài đặt & chạy trên máy mới (sau khi clone GitHub)

### Yêu cầu môi trường
- **.NET 10 SDK** (hoặc Visual Studio 2022/2026 bản mới nhất).
- **SQL Server** (SQL Server Express, Developer hoặc LocalDB đi kèm Visual Studio).

### Bước 1: Cấu hình chuỗi kết nối SQL Server riêng theo máy
**Không cần sửa trực tiếp `appsettings.json`** (để tránh đè cấu hình nhau khi `git pull`/`push`). Hãy copy file `appsettings.Local.example.json` thành **`appsettings.Local.json`** (đã được thêm vào `.gitignore`) và đổi `Server` thành tên SQL Server trên máy bạn:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=.;Database=EContractHubDB;Trusted_Connection=True;TrustServerCertificate=True;"
  }
}
```

Các tên `Server` phổ biến trên Windows:
- `Server=.;` hoặc `Server=localhost;` (nếu cài SQL Server bản mặc định `MSSQLSERVER`)
- `Server=.\SQLEXPRESS;` (nếu cài SQL Server Express)
- `Server=(localdb)\MSSQLLocalDB;` (nếu dùng LocalDB đi kèm Visual Studio — không cần cài SSMS)

> **Lưu ý:** Đảm bảo dịch vụ `SQL Server (MSSQLSERVER)` hoặc `SQL Server (SQLEXPRESS)` đang ở trạng thái **Running** trong `services.msc`.

### Bước 2: Khởi tạo Database (Tự động hoặc chạy tay)
- **Cách 1 (Khuyên dùng — tự động):** Bỏ qua bước chạy SQL, chuyển thẳng sang Bước 3. Khi chạy ứng dụng, `DbSeeder` sẽ tự gọi `EnsureCreated()` tạo database `EContractHubDB`, 4 bảng (`Users`, `Contracts`, `ContractVersions`, `AuditLogs`) và 3 tài khoản mẫu.
- **Cách 2 (Chạy tay trong SSMS):** Mở file `Database/EContractHubDB.sql` trong SSMS và nhấn **Execute (F5)** để tạo sẵn DB & 4 bảng, sau đó chạy ứng dụng để `DbSeeder` tự thêm 3 tài khoản mẫu kèm cặp khóa RSA-2048.

> **Không cần import dữ liệu bảng `Users` từ máy khác**, vì `PrivateKeyXml` được mã hóa bằng ASP.NET Core Data Protection theo khóa riêng trong thư mục `Storage/Keys/` của từng máy.

### Bước 3: Chạy ứng dụng
Mở `EContractHub.slnx` bằng Visual Studio nhấn **F5**, hoặc chạy lệnh:

```powershell
dotnet run
```

### Tài khoản demo được tự động tạo (mật khẩu chung: `123456`)
- **Admin:** `admin@econtract.vn`
- **Doanh nghiệp mẫu A:** `bena@abc.vn`
- **Doanh nghiệp mẫu B:** `benb@xyz.vn`
