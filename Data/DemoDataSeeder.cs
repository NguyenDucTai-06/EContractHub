using System.Text;
using EContractHub.Models.Entities;
using EContractHub.Models.ViewModels;
using EContractHub.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EContractHub.Data;

/// <summary>
/// Tự động nạp bộ dữ liệu demo đầy đủ tất cả kịch bản trên web vào SQL Server (EContractHubDB)
/// đồng bộ với tệp XML chuẩn Contract.xsd và chữ ký số W3C XMLDSig (RSA-SHA256) trong Storage/Contracts/.
/// Chỉ chạy 1 lần khi bảng Contracts đang trống (idempotent).
/// </summary>
public static class DemoDataSeeder
{
    private const string DemoIp = "127.0.0.1";

    public static async Task SeedAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var keyProtector = scope.ServiceProvider.GetRequiredService<KeyProtectionService>();
        var contractService = scope.ServiceProvider.GetRequiredService<XmlContractService>();
        var signatureService = scope.ServiceProvider.GetRequiredService<XmlSignatureService>();
        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DemoDataSeeder");

        // Idempotent: bỏ qua nếu Database đã có hợp đồng
        if (await dbContext.Contracts.AnyAsync())
        {
            return;
        }

        logger.LogInformation("Bảng Contracts đang trống — bắt đầu nạp bộ dữ liệu demo đầy đủ các trường hợp vào EContractHubDB...");

        // 1. Đảm bảo đủ 5 tài khoản demo (3 tài khoản gốc + 2 doanh nghiệp mở rộng để test phân quyền & XPath MST)
        var adminUser = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == "admin@econtract.vn");
        var sideAUser = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == "bena@abc.vn");
        var sideBUser = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == "benb@xyz.vn");

        if (adminUser == null || sideAUser == null || sideBUser == null)
        {
            logger.LogWarning("Chưa tìm thấy đủ 3 tài khoản gốc trong bảng Users; bỏ qua DemoDataSeeder.");
            return;
        }

        var deltaUser = await EnsureDemoUserAsync(
            dbContext,
            keyProtector,
            email: "delta@deltatech.vn",
            fullName: "Lê Minh Đức (Đại diện Delta Tech)",
            organizationName: "Công ty Cổ phần Công nghệ Delta",
            taxCode: "0315556677",
            role: "SideB");

        var omegaUser = await EnsureDemoUserAsync(
            dbContext,
            keyProtector,
            email: "omega@omegacorp.vn",
            fullName: "Phạm Thu Hà (Đại diện Omega Corp)",
            organizationName: "Công ty TNHH Thương mại & Logistics Omega",
            taxCode: "0401122334",
            role: "SideA");

        // Bảo đảm EffectiveDate >= cả UTC Date và Local Date để luôn đạt ValidateLogicalDateRules
        var baseDate = DateTime.Today >= DateTime.UtcNow.Date ? DateTime.Today : DateTime.UtcNow.Date;

        PartyViewModel PartyAbc() => new()
        {
            OrganizationName = "Công ty TNHH Công nghệ ABC",
            TaxCode = "0312345678",
            Representative = "Nguyễn Văn An",
            Position = "Giám đốc",
            Address = "Số 123 Nguyễn Huệ, Quận 1, TP. Hồ Chí Minh",
            Email = "bena@abc.vn",
            Phone = "0901234567"
        };

        PartyViewModel PartyXyz() => new()
        {
            OrganizationName = "Công ty Cổ phần Giải pháp XYZ",
            TaxCode = "0109876543001",
            Representative = "Trần Thị Bình",
            Position = "Tổng Giám đốc",
            Address = "Tầng 10, Tòa nhà Keangnam, Cầu Giấy, Hà Nội",
            Email = "benb@xyz.vn",
            Phone = "0987654321"
        };

        PartyViewModel PartyDelta() => new()
        {
            OrganizationName = "Công ty Cổ phần Công nghệ Delta",
            TaxCode = "0315556677",
            Representative = "Lê Minh Đức",
            Position = "Phó Tổng Giám đốc",
            Address = "Số 88 Võ Văn Tần, Quận 3, TP. Hồ Chí Minh",
            Email = "delta@deltatech.vn",
            Phone = "0912345678"
        };

        PartyViewModel PartyOmega() => new()
        {
            OrganizationName = "Công ty TNHH Thương mại & Logistics Omega",
            TaxCode = "0401122334",
            Representative = "Phạm Thu Hà",
            Position = "Giám đốc Điều hành",
            Address = "Số 45 Bạch Đằng, Quận Hải Châu, TP. Đà Nẵng",
            Email = "omega@omegacorp.vn",
            Phone = "0938112233"
        };

        // =========================================================================
        // 1. HD-DEMO-001: Bản nháp (Draft, v1, 0/2 chữ ký, VND)
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-001",
            Title = "Hợp đồng Cung cấp Dịch vụ Bảo trì Hệ thống ERP",
            ContractType = "Hợp đồng Dịch vụ CNTT",
            EffectiveDate = baseDate.AddDays(2),
            ExpirationDate = baseDate.AddYears(1),
            TotalValue = 120_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo bản nháp hợp đồng bảo trì hệ thống ERP năm tài chính mới.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Phạm vi dịch vụ bảo trì",
                    Content = "Bên A cung cấp dịch vụ bảo trì định kỳ, vá lỗi bảo mật và tối ưu hiệu năng hệ thống ERP đang vận hành tại Bên B trong suốt thời hạn hợp đồng."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và lịch thanh toán",
                    Content = "Tổng giá trị dịch vụ là 120.000.000 VND (đã bao gồm VAT). Bên B thanh toán chia làm 2 đợt qua chuyển khoản ngân hàng trong vòng 15 ngày kể từ khi nhận hóa đơn điện tử hợp lệ."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo mật thông tin doanh nghiệp",
                    Content = "Hai bên cam kết bảo mật tuyệt đối toàn bộ dữ liệu kế toán, tài chính và thông tin khách hàng phát sinh trong quá trình thực hiện dịch vụ bảo trì."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-001 Create", logger);

        // =========================================================================
        // 2. HD-DEMO-002: Bản nháp nhiều phiên bản (v1 -> v2 -> gửi ký -> Bên B yêu cầu sửa trả về Draft -> v3)
        //    Phục vụ kiểm thử XML Diff đủ 4 trạng thái (Added, Modified, Removed, Unchanged) + Banner phản hồi sửa + In XSLT bản cũ
        // =========================================================================
        var demo2V1 = new ContractViewModel
        {
            ContractId = "HD-DEMO-002",
            Title = "Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App",
            ContractType = "Hợp đồng Phát triển Phần mềm",
            EffectiveDate = baseDate.AddDays(3),
            ExpirationDate = baseDate.AddMonths(10),
            TotalValue = 420_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo dự thảo v1 gửi bộ phận kỹ thuật rà soát.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Đối tượng và phạm vi phát triển phần mềm",
                    Content = "Bên A thiết kế, lập trình và bàn giao ứng dụng Mobile App (iOS/Android) cùng cổng quản trị Web phục vụ chăm sóc khách hàng của Bên B."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và phương thức thanh toán",
                    Content = "Tổng giá trị hợp đồng là 420.000.000 VND. Bên B thanh toán 40% tạm ứng và 60% trong vòng 10 ngày sau khi nghiệm thu giai đoạn cuối."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Tiến độ bàn giao và nghiệm thu",
                    Content = "Thời gian triển khai dự kiến là 16 tuần kể từ ngày hợp đồng có hiệu lực, chia thành 3 mốc nghiệm thu chính."
                },
                new()
                {
                    Order = 4,
                    Id = "C4",
                    Title = "Điều 4: Giai đoạn thử nghiệm nội bộ (Pilot)",
                    Content = "Hai bên tổ chức chạy thử nghiệm nội bộ trong 14 ngày trên môi trường Sandbox riêng biệt trước khi đánh giá mở rộng."
                }
            }
        };
        EnsureOk(await contractService.CreateContractAsync(demo2V1, sideAUser.UserId, DemoIp), "HD-DEMO-002 v1", logger);

        // Cập nhật lên v2 (Modified giá trị & Điều 2, Điều 3)
        var demo2V2 = new ContractViewModel
        {
            ContractId = "HD-DEMO-002",
            Title = "Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App",
            ContractType = "Hợp đồng Phát triển Phần mềm",
            EffectiveDate = baseDate.AddDays(3),
            ExpirationDate = baseDate.AddMonths(12),
            TotalValue = 450_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Đối tượng và phạm vi phát triển phần mềm",
                    Content = "Bên A thiết kế, lập trình và bàn giao ứng dụng Mobile App (iOS/Android) cùng cổng quản trị Web phục vụ chăm sóc khách hàng của Bên B."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và phương thức thanh toán",
                    Content = "Tổng giá trị hợp đồng điều chỉnh lên 450.000.000 VND do bổ sung cổng thông báo đẩy (Push Notification). Thanh toán thành 3 đợt theo tiến độ."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Tiến độ bàn giao và nghiệm thu",
                    Content = "Thời gian triển khai điều chỉnh thành 20 tuần, bao gồm đào tạo chuyển giao vận hành và tài liệu kỹ thuật đầy đủ."
                },
                new()
                {
                    Order = 4,
                    Id = "C4",
                    Title = "Điều 4: Giai đoạn thử nghiệm nội bộ (Pilot)",
                    Content = "Hai bên tổ chức chạy thử nghiệm nội bộ trong 14 ngày trên môi trường Sandbox riêng biệt trước khi đánh giá mở rộng."
                }
            }
        };
        EnsureOk(await contractService.UpdateContractAsync(
            "HD-DEMO-002",
            demo2V2,
            sideAUser.UserId,
            "Bổ sung tính năng Push Notification, cập nhật giá trị lên 450 triệu và kéo dài tiến độ lên 20 tuần.",
            DemoIp), "HD-DEMO-002 v2", logger);

        // Gửi đi ký rồi Bên B yêu cầu chỉnh sửa (trả về Draft kèm lý do lưu AuditLogs)
        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-002", sideAUser.UserId, DemoIp), "HD-DEMO-002 SendForSignature", logger);
        EnsureOk(await contractService.RejectContractAsync(
            "HD-DEMO-002",
            sideBUser.UserId,
            "Đề nghị bổ sung điều khoản Cam kết chất lượng dịch vụ (SLA 99.9%), điều chỉnh giá trị gói mở rộng lên 480.000.000 VND (thanh toán 30 ngày) và bỏ điều khoản thử nghiệm nội bộ C4 không còn áp dụng.",
            returnToDraft: true,
            ipAddress: DemoIp), "HD-DEMO-002 RejectToDraft", logger);

        // Cập nhật lên v3 theo yêu cầu của Bên B: C1 & C3 Unchanged, C2 Modified, C4 Removed, C5 Added
        var demo2V3 = new ContractViewModel
        {
            ContractId = "HD-DEMO-002",
            Title = "Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App",
            ContractType = "Hợp đồng Phát triển Phần mềm",
            EffectiveDate = baseDate.AddDays(3),
            ExpirationDate = baseDate.AddMonths(12),
            TotalValue = 480_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Đối tượng và phạm vi phát triển phần mềm",
                    Content = "Bên A thiết kế, lập trình và bàn giao ứng dụng Mobile App (iOS/Android) cùng cổng quản trị Web phục vụ chăm sóc khách hàng của Bên B."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và phương thức thanh toán",
                    Content = "Tổng giá trị hợp đồng chốt ở mức 480.000.000 VND (bao gồm gói SLA 12 tháng). Bên B thanh toán trong vòng 30 ngày kể từ ngày ký biên bản nghiệm thu từng đợt."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Tiến độ bàn giao và nghiệm thu",
                    Content = "Thời gian triển khai điều chỉnh thành 20 tuần, bao gồm đào tạo chuyển giao vận hành và tài liệu kỹ thuật đầy đủ."
                },
                new()
                {
                    Order = 4,
                    Id = "C5",
                    Title = "Điều 4: Cam kết chất lượng dịch vụ (SLA) và bảo mật dữ liệu",
                    Content = "Bên A cam kết thời gian hoạt động hệ thống đạt tối thiểu 99.9%/tháng, hỗ trợ xử lý sự cố mức nghiêm trọng trong vòng 2 giờ và tuân thủ nghiêm quy định bảo mật dữ liệu cá nhân."
                }
            }
        };
        EnsureOk(await contractService.UpdateContractAsync(
            "HD-DEMO-002",
            demo2V3,
            sideAUser.UserId,
            "Hoàn thiện theo phản hồi Bên B: thêm điều khoản SLA (C5), xóa C4, cập nhật thanh toán 30 ngày và tổng giá trị 480 triệu.",
            DemoIp), "HD-DEMO-002 v3", logger);

        // =========================================================================
        // 3. HD-DEMO-003: Đã gửi ký (PendingSign, khóa sửa, 0/2 chữ ký, VND)
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-003",
            Title = "Hợp đồng Triển khai Hạ tầng Điện toán Đám mây & Bảo mật",
            ContractType = "Hợp đồng Hạ tầng Cloud",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddYears(1),
            TotalValue = 260_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo hợp đồng triển khai hạ tầng Cloud và gửi các bên ký số.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Cấu hình hạ tầng đám mây",
                    Content = "Bên A cung cấp cụm máy chủ Cloud High-Availability kèm hệ thống sao lưu tự động hàng ngày và tường lửa ứng dụng Web (WAF) cho Bên B."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị và điều kiện thanh toán",
                    Content = "Giá trị hợp đồng trọn gói 12 tháng là 260.000.000 VND. Thanh toán 50% khi kích hoạt hạ tầng và 50% sau 6 tháng vận hành ổn định."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo mật và cam kết SLA",
                    Content = "Bên A đảm bảo tiêu chuẩn an toàn thông tin ISO 27001, cam kết SLA 99.95% và bồi thường phạt vi phạm nếu thời gian gián đoạn vượt quá ngưỡng cam kết."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-003 Create", logger);
        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-003", sideAUser.UserId, DemoIp), "HD-DEMO-003 SendForSignature", logger);

        // =========================================================================
        // 4. HD-DEMO-004: Đã ký 1/2 bên (PartiallySigned — Bên A đã ký RSA-SHA256, chờ Bên B ký)
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-004",
            Title = "Hợp đồng Tư vấn Chuyển đổi Số & An toàn Thông tin",
            ContractType = "Hợp đồng Tư vấn",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddMonths(9),
            TotalValue = 350_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo hợp đồng tư vấn chuyển đổi số để Bên A ký trước và chuyển Bên B ký nối tiếp.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Nội dung tư vấn chuyển đổi số",
                    Content = "Bên A thực hiện khảo sát quy trình nghiệp vụ, đánh giá mức độ trưởng thành số và xây dựng lộ trình chuyển đổi số giai đoạn 2026-2028 cho Bên B."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Phí tư vấn và tiến độ thanh toán",
                    Content = "Tổng phí tư vấn là 350.000.000 VND, thanh toán trong 15 ngày làm việc sau khi bàn giao báo cáo khảo sát và lộ trình tổng thể."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Quyền sở hữu trí tuệ và bảo mật",
                    Content = "Toàn bộ tài liệu tư vấn bàn giao thuộc quyền sử dụng của Bên B. Hai bên cam kết bảo mật toàn bộ thông tin nội bộ trong vòng 3 năm kể từ ngày kết thúc hợp đồng."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-004 Create", logger);
        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-004", sideAUser.UserId, DemoIp), "HD-DEMO-004 SendForSignature", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-004", sideAUser.UserId, DemoIp), "HD-DEMO-004 Sign SideA", logger);

        // =========================================================================
        // 5. HD-DEMO-005: Đã ký đủ 2/2 bên hợp lệ (Signed, 2 phiên bản v1 -> v2, VND)
        //    Test dấu mộc xanh XSLT, VerifyXml công khai, RSS Feed, XML Diff v1 vs v2
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-005",
            Title = "Hợp đồng Cung cấp Bản quyền Phần mềm Quản trị Nhân sự HRM",
            ContractType = "Hợp đồng Bản quyền Phần mềm",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddYears(2),
            TotalValue = 680_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo phiên bản v1 cho gói bản quyền 300 người dùng.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Phạm vi cấp phép bản quyền phần mềm",
                    Content = "Bên A cấp quyền sử dụng phần mềm Quản trị Nhân sự HRM cho tối đa 300 tài khoản nhân sự của Bên B trong thời hạn 24 tháng."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị bản quyền và thanh toán",
                    Content = "Giá trị bản quyền phần mềm là 680.000.000 VND. Bên B thanh toán 100% trong vòng 20 ngày kể từ ngày kích hoạt khóa bản quyền."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo mật dữ liệu nhân sự",
                    Content = "Bên A áp dụng mã hóa dữ liệu chuẩn AES-256 và không chia sẻ thông tin nhân sự của Bên B cho bất kỳ bên thứ ba nào."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-005 v1", logger);

        EnsureOk(await contractService.UpdateContractAsync("HD-DEMO-005", new ContractViewModel
        {
            ContractId = "HD-DEMO-005",
            Title = "Hợp đồng Cung cấp Bản quyền Phần mềm Quản trị Nhân sự HRM",
            ContractType = "Hợp đồng Bản quyền Phần mềm",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddYears(2),
            TotalValue = 750_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Phạm vi cấp phép bản quyền phần mềm",
                    Content = "Bên A cấp quyền sử dụng phần mềm Quản trị Nhân sự HRM cho tối đa 500 tài khoản nhân sự kèm phân hệ chấm công sinh trắc học trong thời hạn 24 tháng."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị bản quyền và thanh toán",
                    Content = "Giá trị hợp đồng sau khi mở rộng lên 500 tài khoản là 750.000.000 VND. Bên B thanh toán thành 2 đợt (50% khi ký kết, 50% sau khi hoàn tất đào tạo)."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo mật dữ liệu nhân sự",
                    Content = "Bên A áp dụng mã hóa dữ liệu chuẩn AES-256 và không chia sẻ thông tin nhân sự của Bên B cho bất kỳ bên thứ ba nào."
                },
                new()
                {
                    Order = 4,
                    Id = "C4",
                    Title = "Điều 4: Bảo hành và hỗ trợ kỹ thuật 24/7",
                    Content = "Bên A cung cấp dịch vụ bảo hành miễn phí, cập nhật phiên bản luật lao động mới và hỗ trợ kỹ thuật 24/7 trong suốt thời hạn bản quyền."
                }
            }
        }, sideAUser.UserId, "Nâng gói bản quyền từ 300 lên 500 tài khoản, bổ sung điều khoản bảo hành 24/7 và chốt giá trị 750 triệu.", DemoIp), "HD-DEMO-005 v2", logger);

        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-005", sideAUser.UserId, DemoIp), "HD-DEMO-005 SendForSignature", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-005", sideAUser.UserId, DemoIp), "HD-DEMO-005 Sign SideA", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-005", sideBUser.UserId, DemoIp), "HD-DEMO-005 Sign SideB", logger);

        // =========================================================================
        // 6. HD-DEMO-006: Đã ký đủ 2/2 bên (Signed, USD, đa doanh nghiệp: XYZ đóng vai Bên A -> Delta đóng vai Bên B)
        //    Test phân quyền cô lập (bena@abc.vn không thấy / bị 403), vai trò ký động, lọc XPath MST 0315556677
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-006",
            Title = "Hợp đồng Xuất khẩu Phần mềm & Bảo trì Nền tảng API Tích hợp",
            ContractType = "Hợp đồng Gia công Quốc tế",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddYears(1),
            TotalValue = 25_000m,
            Currency = "USD",
            Status = "Draft",
            SideA = PartyXyz(),
            SideB = PartyDelta(),
            ChangeSummary = "Khởi tạo hợp đồng tích hợp nền tảng API thanh toán bằng USD giữa XYZ (Bên A) và Delta (Bên B).",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Phạm vi cung cấp nền tảng API",
                    Content = "Bên A (Công ty Cổ phần Giải pháp XYZ) cung cấp bộ API tích hợp dữ liệu XML chuẩn quốc tế và dịch vụ vận hành kỹ thuật cho Bên B (Công ty Cổ phần Công nghệ Delta)."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng bằng USD và thanh toán",
                    Content = "Tổng giá trị hợp đồng là 25.000 USD, thanh toán qua chuyển khoản ngân hàng theo tỷ giá bán ra của Vietcombank tại ngày lập hóa đơn."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo hành, bản quyền và phạt vi phạm",
                    Content = "Bên A bảo hành mã nguồn trong 12 tháng, đảm bảo không vi phạm bản quyền bên thứ ba; mức phạt vi phạm tiến độ tối đa 8% giá trị phần nghĩa vụ bị vi phạm."
                }
            }
        }, sideBUser.UserId, DemoIp), "HD-DEMO-006 Create", logger);
        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-006", sideBUser.UserId, DemoIp), "HD-DEMO-006 SendForSignature", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-006", sideBUser.UserId, DemoIp), "HD-DEMO-006 Sign SideA (XYZ)", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-006", deltaUser.UserId, DemoIp), "HD-DEMO-006 Sign SideB (Delta)", logger);

        // =========================================================================
        // 7. HD-DEMO-007: Bị từ chối hẳn (Rejected, EUR, Omega -> ABC)
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-007",
            Title = "Hợp đồng Nhượng quyền Giải pháp Thanh toán Quốc tế",
            ContractType = "Hợp đồng Nhượng quyền",
            EffectiveDate = baseDate.AddDays(5),
            ExpirationDate = baseDate.AddYears(2),
            TotalValue = 18_500m,
            Currency = "EUR",
            Status = "Draft",
            SideA = PartyOmega(),
            SideB = PartyAbc(),
            ChangeSummary = "Khởi tạo đề xuất hợp đồng nhượng quyền giải pháp thanh toán EUR.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Nội dung nhượng quyền thương mại",
                    Content = "Bên A chuyển giao quyền khai thác cổng thanh toán đa tiền tệ khu vực Châu Âu cho Bên B trong phạm vi lãnh thổ Việt Nam."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Phí nhượng quyền và phạt vi phạm",
                    Content = "Phí nhượng quyền ban đầu là 18.500 EUR. Mức phạt vi phạm điều khoản độc quyền là 15% tổng giá trị hợp đồng."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Sự kiện bất khả kháng",
                    Content = "Các bên được miễn trách nhiệm nếu không thể thực hiện nghĩa vụ do thiên tai, chiến tranh hoặc thay đổi chính sách pháp luật đột ngột."
                }
            }
        }, omegaUser.UserId, DemoIp), "HD-DEMO-007 Create", logger);
        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-007", omegaUser.UserId, DemoIp), "HD-DEMO-007 SendForSignature", logger);
        EnsureOk(await contractService.RejectContractAsync(
            "HD-DEMO-007",
            sideAUser.UserId,
            "Mức phạt vi phạm 15% vượt khung quy định tối đa 8% theo Luật Thương mại và tỷ giá thanh toán EUR chưa phù hợp chính sách nội bộ, Bên B từ chối ký kết hợp đồng này.",
            returnToDraft: false,
            ipAddress: DemoIp), "HD-DEMO-007 RejectPermanent", logger);

        // =========================================================================
        // 8. HD-DEMO-008: Đã hủy (Cancelled, VND, ABC -> Delta)
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-008",
            Title = "Hợp đồng Thuê Thiết bị Máy chủ Dự phòng Ngắn hạn",
            ContractType = "Hợp đồng Thuê Thiết bị",
            EffectiveDate = baseDate.AddDays(4),
            ExpirationDate = baseDate.AddMonths(3),
            TotalValue = 85_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyDelta(),
            ChangeSummary = "Khởi tạo hợp đồng thuê máy chủ dự phòng quý hiện tại.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Danh mục thiết bị máy chủ cho thuê",
                    Content = "Bên A cho Bên B thuê 02 máy chủ vật lý cấu hình dự phòng đặt tại Trung tâm dữ liệu tiêu chuẩn Tier 3 trong 03 tháng."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá thuê và bảo hành thiết bị",
                    Content = "Tổng giá thuê là 85.000.000 VND. Bên A chịu trách nhiệm bảo hành và thay thế linh kiện hỏng hóc trong vòng 4 giờ làm việc."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-008 Create", logger);
        EnsureOk(await contractService.CancelContractAsync(
            "HD-DEMO-008",
            sideAUser.UserId,
            "Hai bên thống nhất hủy hợp đồng ngắn hạn để chuyển sang gói hạ tầng điện toán đám mây dài hạn trong quý tới.",
            DemoIp), "HD-DEMO-008 Cancel", logger);

        // =========================================================================
        // 9. HD-DEMO-009: Bị giả mạo sau khi ký (Tampered — 2/2 đã ký thật -> bị sửa trái phép giá trị trong XML)
        //    Test KPI Bị giả mạo, Banner đỏ Details, Watermark đỏ XSLT, VerifyXml phát hiện ngay
        // =========================================================================
        EnsureOk(await contractService.CreateContractAsync(new ContractViewModel
        {
            ContractId = "HD-DEMO-009",
            Title = "Hợp đồng Cung cấp Thiết bị Mạng & Tường lửa Doanh nghiệp",
            ContractType = "Hợp đồng Mua bán Thiết bị",
            EffectiveDate = baseDate.AddDays(1),
            ExpirationDate = baseDate.AddYears(1),
            TotalValue = 420_000_000m,
            Currency = "VND",
            Status = "Draft",
            SideA = PartyAbc(),
            SideB = PartyXyz(),
            ChangeSummary = "Khởi tạo hợp đồng cung cấp thiết bị mạng & tường lửa doanh nghiệp.",
            Clauses = new List<ClauseViewModel>
            {
                new()
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Chủng loại thiết bị và bảo hành chính hãng",
                    Content = "Bên A cung cấp, lắp đặt và cấu hình 02 thiết bị tường lửa thế hệ mới (Next-Gen Firewall) kèm bảo hành chính hãng 24 tháng."
                },
                new()
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và thanh toán",
                    Content = "Tổng giá trị thiết bị và dịch vụ lắp đặt là 420.000.000 VND, thanh toán trong vòng 15 ngày sau khi nghiệm thu bàn giao."
                },
                new()
                {
                    Order = 3,
                    Id = "C3",
                    Title = "Điều 3: Bảo mật cấu hình hệ thống",
                    Content = "Bên A bàn giao toàn bộ tài khoản quản trị và cam kết bảo mật sơ đồ mạng cũng như cấu hình tường lửa của Bên B."
                }
            }
        }, sideAUser.UserId, DemoIp), "HD-DEMO-009 Create", logger);

        EnsureOk(await contractService.SendForSignatureAsync("HD-DEMO-009", sideAUser.UserId, DemoIp), "HD-DEMO-009 SendForSignature", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-009", sideAUser.UserId, DemoIp), "HD-DEMO-009 Sign SideA", logger);
        EnsureOk(await signatureService.SignContractAsync("HD-DEMO-009", sideBUser.UserId, DemoIp), "HD-DEMO-009 Sign SideB", logger);

        // Giả lập kẻ gian chỉnh sửa trực tiếp tệp XML sau khi cả 2 bên đã ký số (420 triệu -> 920 triệu)
        var tamperFilePath = Path.Combine(env.ContentRootPath, "Storage", "Contracts", "HD-DEMO-009-v1.xml");
        if (File.Exists(tamperFilePath))
        {
            var signedXml = await File.ReadAllTextAsync(tamperFilePath, Encoding.UTF8);
            var tamperedXml = signedXml
                .Replace("<TotalValue>420000000.00</TotalValue>", "<TotalValue>920000000.00</TotalValue>", StringComparison.Ordinal)
                .Replace("420.000.000 VND", "920.000.000 VND", StringComparison.Ordinal);

            await File.WriteAllTextAsync(tamperFilePath, tamperedXml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            // Gọi VerifyAndSyncTamperStatusAsync để đồng bộ Contracts.Status = "Tampered" và ghi AuditLog VerifyFailed
            await signatureService.VerifyAndSyncTamperStatusAsync("HD-DEMO-009", adminUser.UserId, DemoIp);
        }

        // Ghi thêm 1 lần xuất đồng bộ DB -> XML để trang /Contract/Sync có thời gian đồng bộ gần nhất và AuditLogs có Action ExportDbToXml
        await contractService.ExportDbToXmlAsync(adminUser.UserId, DemoIp);

        logger.LogInformation("Hoàn tất nạp 9 hợp đồng demo (12 tệp XML phiên bản) và 5 tài khoản vào SQL Server EContractHubDB.");
    }

    private static async Task<User> EnsureDemoUserAsync(
        AppDbContext dbContext,
        KeyProtectionService keyProtector,
        string email,
        string fullName,
        string organizationName,
        string taxCode,
        string role)
    {
        var existing = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (existing != null)
        {
            return existing;
        }

        var keys = DbSeeder.GenerateRsaKeyPairXml();
        var user = new User
        {
            Email = email,
            FullName = fullName,
            OrganizationName = organizationName,
            TaxCode = taxCode,
            Role = role,
            PublicKeyXml = keys.PublicKeyXml,
            PrivateKeyXml = keyProtector.Protect(keys.PrivateKeyXml),
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = DbSeeder.HashPassword(user, "123456");

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();
        return user;
    }

    private static void EnsureOk<T>(ContractOperationResult<T> result, string stepName, ILogger logger)
    {
        if (!result.Success)
        {
            var errDetails = result.ValidationErrors.Count > 0
                ? string.Join(" | ", result.ValidationErrors.Select(e => e.ToString()))
                : result.Message;
            logger.LogError("DemoDataSeeder lỗi tại bước {Step}: {Error}", stepName, errDetails);
            throw new InvalidOperationException($"DemoDataSeeder thất bại tại bước '{stepName}': {errDetails}");
        }
    }
}
