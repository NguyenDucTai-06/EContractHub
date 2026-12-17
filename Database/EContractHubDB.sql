/*
===============================================================================
  E-CONTRACT HUB - SQL SERVER DATABASE SCRIPT
  Tương thích 100% với AppDbContext (EF Core .NET 10)
===============================================================================
  HƯỚNG DẪN SỬ DỤNG:
  1. Mở SQL Server Management Studio (SSMS) và kết nối vào SQL Server máy bạn.
  2. Chạy toàn bộ file script này (nhấn Execute / F5).
  3. Mở file appsettings.json trong project và đổi:
       Server=NguyenDucTai
     thành tên SQL Server máy bạn (ví dụ: Server=.; hoặc Server=.\SQLEXPRESS;
     hoặc Server=(localdb)\MSSQLLocalDB;).
  4. Chạy ứng dụng (F5 trong Visual Studio hoặc `dotnet run`).

  LƯU Ý VỀ DỮ LIỆU MẪU:
  - Script này cố ý KHÔNG chèn sẵn bảng Users vì cột PrivateKeyXml được mã hóa
    bằng ASP.NET Core Data Protection (IDataProtector) gắn với khóa riêng trong
    thư mục Storage/Keys/ của từng máy.
  - Khi bạn chạy ứng dụng lần đầu, lớp Data/DbSeeder.cs sẽ TỰ ĐỘNG phát hiện
    bảng Users đang trống và tạo 3 tài khoản mẫu (mật khẩu chung: 123456) kèm
    cặp khóa RSA-2048 được mã hóa đúng theo máy của bạn:
      + admin@econtract.vn  (Admin)
      + bena@abc.vn         (SideA)
      + benb@xyz.vn         (SideB)
  - Lưu ý thêm: Bạn thậm chí KHÔNG BẮT BUỘC chạy tay file SQL này — chỉ cần sửa
    Connection String trong appsettings.json rồi chạy app, EF Core EnsureCreated()
    cũng sẽ tự tạo database và 4 bảng giống hệt như dưới đây.
===============================================================================
*/

IF DB_ID(N'EContractHubDB') IS NULL
BEGIN
    CREATE DATABASE [EContractHubDB];
END
GO

USE [EContractHubDB];
GO

-- ============================================================================
-- 1. Bảng Users (Tài khoản & Cặp khóa RSA-2048 định dạng XML)
-- ============================================================================
IF OBJECT_ID(N'[dbo].[Users]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Users] (
        [UserId]           INT IDENTITY(1, 1) NOT NULL,
        [Email]            NVARCHAR(255)      NOT NULL,
        [PasswordHash]     NVARCHAR(500)      NOT NULL,
        [FullName]         NVARCHAR(200)      NOT NULL,
        [OrganizationName] NVARCHAR(255)      NULL,
        [TaxCode]          NVARCHAR(20)       NULL,
        [Role]             NVARCHAR(20)       NOT NULL,
        [PublicKeyXml]     NVARCHAR(MAX)      NOT NULL,
        [PrivateKeyXml]    NVARCHAR(MAX)      NOT NULL,
        [CreatedAt]        DATETIME2(7)       NOT NULL CONSTRAINT [DF_Users_CreatedAt] DEFAULT (GETUTCDATE()),

        CONSTRAINT [PK_Users] PRIMARY KEY CLUSTERED ([UserId] ASC),
        CONSTRAINT [CK_Users_Role] CHECK ([Role] IN ('Admin', 'SideA', 'SideB'))
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_Users_Email]
        ON [dbo].[Users] ([Email] ASC);
END
GO

-- ============================================================================
-- 2. Bảng Contracts (Chỉ lưu Metadata; nội dung gốc nằm trong Storage/Contracts/*.xml)
-- ============================================================================
IF OBJECT_ID(N'[dbo].[Contracts]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Contracts] (
        [ContractId]      NVARCHAR(50)    NOT NULL,
        [Title]           NVARCHAR(300)   NOT NULL,
        [TotalValue]      DECIMAL(18, 2)  NOT NULL,
        [Currency]        NVARCHAR(10)    NOT NULL CONSTRAINT [DF_Contracts_Currency] DEFAULT (N'VND'),
        [Status]          NVARCHAR(30)    NOT NULL CONSTRAINT [DF_Contracts_Status] DEFAULT (N'Draft'),
        [CurrentVersion]  INT             NOT NULL CONSTRAINT [DF_Contracts_CurrentVersion] DEFAULT (1),
        [XmlFilePath]     NVARCHAR(500)   NOT NULL,
        [CreatedByUserId] INT             NOT NULL,
        [SideAUserId]     INT             NULL,
        [SideBUserId]     INT             NULL,
        [CreatedAt]       DATETIME2(7)    NOT NULL CONSTRAINT [DF_Contracts_CreatedAt] DEFAULT (GETUTCDATE()),
        [UpdatedAt]       DATETIME2(7)    NOT NULL CONSTRAINT [DF_Contracts_UpdatedAt] DEFAULT (GETUTCDATE()),
        [SignedAt]        DATETIME2(7)    NULL,

        CONSTRAINT [PK_Contracts] PRIMARY KEY CLUSTERED ([ContractId] ASC),
        CONSTRAINT [CK_Contracts_TotalValue] CHECK ([TotalValue] > 0),
        CONSTRAINT [CK_Contracts_CurrentVersion] CHECK ([CurrentVersion] >= 1),
        CONSTRAINT [CK_Contracts_Status] CHECK ([Status] IN ('Draft', 'Pending', 'PendingSign', 'PartiallySigned', 'Signed', 'Rejected', 'Cancelled', 'Tampered')),

        CONSTRAINT [FK_Contracts_Users_CreatedByUserId] FOREIGN KEY ([CreatedByUserId])
            REFERENCES [dbo].[Users] ([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Contracts_Users_SideAUserId] FOREIGN KEY ([SideAUserId])
            REFERENCES [dbo].[Users] ([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Contracts_Users_SideBUserId] FOREIGN KEY ([SideBUserId])
            REFERENCES [dbo].[Users] ([UserId]) ON DELETE NO ACTION
    );

    CREATE NONCLUSTERED INDEX [IX_Contracts_Status]
        ON [dbo].[Contracts] ([Status] ASC);

    CREATE NONCLUSTERED INDEX [IX_Contracts_CreatedAt]
        ON [dbo].[Contracts] ([CreatedAt] ASC);

    CREATE NONCLUSTERED INDEX [IX_Contracts_CreatedByUserId]
        ON [dbo].[Contracts] ([CreatedByUserId] ASC);

    CREATE NONCLUSTERED INDEX [IX_Contracts_SideAUserId]
        ON [dbo].[Contracts] ([SideAUserId] ASC);

    CREATE NONCLUSTERED INDEX [IX_Contracts_SideBUserId]
        ON [dbo].[Contracts] ([SideBUserId] ASC);
END
GO

-- ============================================================================
-- 3. Bảng ContractVersions (Lịch sử các phiên bản XML v1, v2, v3...)
-- ============================================================================
IF OBJECT_ID(N'[dbo].[ContractVersions]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ContractVersions] (
        [VersionId]       INT IDENTITY(1, 1) NOT NULL,
        [ContractId]      NVARCHAR(50)       NOT NULL,
        [VersionNumber]   INT                NOT NULL,
        [XmlFilePath]     NVARCHAR(500)      NOT NULL,
        [FileHashSha256]  NVARCHAR(128)      NULL,
        [ChangeSummary]   NVARCHAR(500)      NULL,
        [CreatedByUserId] INT                NOT NULL,
        [CreatedAt]       DATETIME2(7)       NOT NULL CONSTRAINT [DF_ContractVersions_CreatedAt] DEFAULT (GETUTCDATE()),

        CONSTRAINT [PK_ContractVersions] PRIMARY KEY CLUSTERED ([VersionId] ASC),
        CONSTRAINT [CK_ContractVersions_VersionNumber] CHECK ([VersionNumber] >= 1),

        CONSTRAINT [FK_ContractVersions_Contracts_ContractId] FOREIGN KEY ([ContractId])
            REFERENCES [dbo].[Contracts] ([ContractId]) ON DELETE CASCADE,
        CONSTRAINT [FK_ContractVersions_Users_CreatedByUserId] FOREIGN KEY ([CreatedByUserId])
            REFERENCES [dbo].[Users] ([UserId]) ON DELETE NO ACTION
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_ContractVersions_ContractId_VersionNumber]
        ON [dbo].[ContractVersions] ([ContractId] ASC, [VersionNumber] ASC);

    CREATE NONCLUSTERED INDEX [IX_ContractVersions_CreatedByUserId]
        ON [dbo].[ContractVersions] ([CreatedByUserId] ASC);
END
GO

-- ============================================================================
-- 4. Bảng AuditLogs (Nhật ký kiểm toán toàn hệ thống)
-- ============================================================================
IF OBJECT_ID(N'[dbo].[AuditLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AuditLogs] (
        [AuditLogId] BIGINT IDENTITY(1, 1) NOT NULL,
        [ContractId] NVARCHAR(50)          NULL,
        [UserId]     INT                   NULL,
        [Action]     NVARCHAR(100)         NOT NULL,
        [Details]    NVARCHAR(2000)        NULL,
        [IpAddress]  NVARCHAR(50)          NULL,
        [Timestamp]  DATETIME2(7)          NOT NULL CONSTRAINT [DF_AuditLogs_Timestamp] DEFAULT (GETUTCDATE()),

        CONSTRAINT [PK_AuditLogs] PRIMARY KEY CLUSTERED ([AuditLogId] ASC),

        CONSTRAINT [FK_AuditLogs_Contracts_ContractId] FOREIGN KEY ([ContractId])
            REFERENCES [dbo].[Contracts] ([ContractId]) ON DELETE SET NULL,
        CONSTRAINT [FK_AuditLogs_Users_UserId] FOREIGN KEY ([UserId])
            REFERENCES [dbo].[Users] ([UserId]) ON DELETE NO ACTION
    );

    CREATE NONCLUSTERED INDEX [IX_AuditLogs_Timestamp]
        ON [dbo].[AuditLogs] ([Timestamp] ASC);

    CREATE NONCLUSTERED INDEX [IX_AuditLogs_ContractId]
        ON [dbo].[AuditLogs] ([ContractId] ASC);

    CREATE NONCLUSTERED INDEX [IX_AuditLogs_UserId]
        ON [dbo].[AuditLogs] ([UserId] ASC);
END
GO

PRINT N'Khởi tạo database EContractHubDB và 4 bảng thành công! Hãy chạy ứng dụng để DbSeeder tự tạo 3 tài khoản mẫu.';
GO
