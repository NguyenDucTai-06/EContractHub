# DỰ ÁN: E-CONTRACT HUB (Hệ thống Quản lý & Ký kết Hợp đồng Điện tử ứng dụng XML)

## 1. Tech Stack bắt buộc
- Framework: ASP.NET Core MVC tích hợp Web API (.NET 10 LTS), chung 1 Solution.
- Frontend: Razor Views (.cshtml), Bootstrap 5, JavaScript (fetch API), Bootstrap Icons.
- Database: SQL Server (`Server=NguyenDucTai;Database=EContractHubDB;Trusted_Connection=True;TrustServerCertificate=True;`) + Entity Framework Core.
- 4 bảng SQL Server: `Users`, `Contracts`, `ContractVersions`, `AuditLogs`.
- Thư viện XML cốt lõi: `System.Xml.Linq`, `System.Xml.Schema` (`XmlSchemaSet`), `System.Xml.XPath`, `System.Xml.Xsl` (`XslCompiledTransform`), `System.Security.Cryptography.Xml` (`SignedXml`).

## 2. Nguyên tắc kiến trúc bất di bất dịch (XML-First)
1. **File `.xml` là nguồn sự thật duy nhất (Single Source of Truth)** cho toàn bộ nội dung hợp đồng (Metadata, Parties, Clauses, Signatures). KHÔNG lưu nội dung điều khoản vào cột SQL.
2. **SQL Server** chỉ lưu metadata (`ContractId`, `Title`, `TotalValue`, `Status`, `CurrentVersion`, `XmlFilePath`) để lọc nhanh, quản lý phân quyền và đồng bộ 2 chiều DB <-> XML.
3. Mọi file XML hợp đồng tạo mới, chỉnh sửa hoặc Import từ ngoài ĐỀU BẮT BUỘC đi qua `XmlValidationService` kiểm tra theo `Storage/Schemas/Contract.xsd` (namespace `http://econtracthub.vn/schema/v1`) trước khi lưu.
4. Mọi thao tác ký số dùng chuẩn W3C XMLDSig (`SignedXml`, RSA-SHA256, `PreserveWhitespace = true`) gắn thẻ `<Signature>` vào bên trong `<Signatures>`. Khi mở hợp đồng, luôn tự động Verify chữ ký; nếu file bị sửa trái phép, trả về trạng thái `Tampered` và hiện cảnh báo đỏ.
5. Hỗ trợ 2 chức năng quản trị rõ ràng: Xuất DB -> XML và Import/Đồng bộ XML -> DB.
6. Cung cấp thêm 1 endpoint API trả về `application/xml` (RSS 2.0) danh sách hợp đồng mới ký.

## 3. Cấu trúc thư mục chuẩn
- `Controllers/` (MVC) và `Controllers/Api/` (REST API)
- `Data/` (`AppDbContext`, `DbSeeder`)
- `Models/Entities/` và `Models/ViewModels/`
- `Services/`: `XmlContractService`, `XmlValidationService`, `XmlSignatureService`, `XmlDiffService`
- `Storage/Schemas/Contract.xsd`
- `Storage/Transforms/Contract.xslt`
- `Storage/Contracts/` (Lưu file dạng `{ContractId}-v{Version}.xml`)

## 4. Quy tắc làm việc cho Agent
- Trước khi code tính năng mới, luôn tạo Implementation Plan để người dùng duyệt trước.
- Không tự ý đổi sang React hay bỏ các bước Validate XSD / XSLT.
- Giao diện hiển thị bằng tiếng Việt chuyên nghiệp, sạch sẽ (phong cách SaaS hiện đại).
- Sau mỗi bước code, tự chạy `dotnet build` để kiểm tra lỗi biên dịch trước khi báo hoàn thành.