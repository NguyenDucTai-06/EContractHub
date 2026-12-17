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

  LƯU Ý VỀ DỮ LIỆU DEMO:
  - Phần 5 ở cuối script này chèn sẵn toàn bộ dữ liệu demo (có IF NOT EXISTS,
    chạy lại nhiều lần không lỗi):
      + 5 tài khoản mẫu (mật khẩu chung: 123456):
        admin@econtract.vn (Admin), bena@abc.vn (SideA), benb@xyz.vn (SideB),
        delta@deltatech.vn (SideB), omega@omegacorp.vn (SideA)
      + 9 hợp đồng demo phủ trọn 7 trạng thái (Draft, PendingSign,
        PartiallySigned, Signed, Rejected, Cancelled, Tampered), 12 phiên bản XML
        khớp 1-1 với thư mục Storage/Contracts/ và đầy đủ nhật ký AuditLogs.
  - Khi chạy ứng dụng web lần đầu, Data/DbSeeder.cs sẽ TỰ ĐỘNG mã hóa cột
    PrivateKeyXml của các tài khoản demo bằng ASP.NET Core Data Protection
    theo khóa riêng trong Storage/Keys/ của máy bạn.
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

-- ============================================================================
-- 5. DỮ LIỆU DEMO ĐẦY ĐỦ CÁC TRƯỜNG HỢP TRÊN WEB (IDEMPOTENT - CHẠY LẠI AN TOÀN)
--    Bao gồm: 5 tài khoản (mật khẩu chung: 123456), 9 hợp đồng phủ toàn bộ
--    7 trạng thái (Draft, PendingSign, PartiallySigned, Signed, Rejected,
--    Cancelled, Tampered), 12 phiên bản XML & đầy đủ nhật ký AuditLogs.
--    Lưu ý: PrivateKeyXml mẫu ở đây chỉ dùng cho môi trường demo/học tập;
--    khi chạy web app, DbSeeder tự động mã hóa bằng ASP.NET Core Data Protection.
-- ============================================================================

-- 5.1. Chèn 5 tài khoản mẫu (mật khẩu chung: 123456)
IF NOT EXISTS (SELECT 1 FROM [dbo].[Users] WHERE [Email] = N'admin@econtract.vn')
BEGIN
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [FullName], [OrganizationName], [TaxCode], [Role], [PublicKeyXml], [PrivateKeyXml], [CreatedAt])
    VALUES (N'admin@econtract.vn', N'AQAAAAIAAYagAAAAECwagLb/bwRgjlj2+XDLVhq5LcEC6YZ53pAqe4+eu86BdMf67LjYcuP9mLg4d12LHg==', N'Quản trị viên Hệ thống', N'E-Contract Hub Vietnam', N'0101234567', N'Admin', N'<RSAKeyValue><Modulus>tagPpfmFv1Gsa5lpSJci50OeXXBjHOoddZj+KXKS2ZqspAnzs/pslMbv0D8U9P5Y9mvDtL+v7jAnDxJ7rkC8RXLMDJfz+2NWNQBPQBWj41nXFjj/4vBbmypCmqeuqIolXGT9PdhSwp5kd26DqeYr6Aoc9YI5K6bFzqNLSgfCzaI3GBFT7PdgJJjLTKbdl7BwVKpXI7P6t1ExPJZR+30M7Z1BX2vKRzOkQFv54xwujV44Oc1fJ81sTr/7W9uUUcnEsmY+egbqpKLb74xsm991q72HYKgG/IF5/aq/zxVbtAUcp7+19WO+imlSwZABWzbNhkuEqkRNSTvVwcShSVVltQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', N'<RSAKeyValue><Modulus>tagPpfmFv1Gsa5lpSJci50OeXXBjHOoddZj+KXKS2ZqspAnzs/pslMbv0D8U9P5Y9mvDtL+v7jAnDxJ7rkC8RXLMDJfz+2NWNQBPQBWj41nXFjj/4vBbmypCmqeuqIolXGT9PdhSwp5kd26DqeYr6Aoc9YI5K6bFzqNLSgfCzaI3GBFT7PdgJJjLTKbdl7BwVKpXI7P6t1ExPJZR+30M7Z1BX2vKRzOkQFv54xwujV44Oc1fJ81sTr/7W9uUUcnEsmY+egbqpKLb74xsm991q72HYKgG/IF5/aq/zxVbtAUcp7+19WO+imlSwZABWzbNhkuEqkRNSTvVwcShSVVltQ==</Modulus><Exponent>AQAB</Exponent><P>yDt7k/GAGFZOXpsr0upOSxmgkZI8QRXLBTQuNYLYpmNoY8Q/QKL1HuZ0CJ9wfUDAXWFGrStdG1d1U1ThO5zOVdnOVJWJope5H6La6cbRCeFfnsGMe0OfnTXsalh9CnUVWF8qtgravxkpajJiYmDbf8vX4gqlivVxjs+3asAVG5s=</P><Q>6EAfsC8ShsX4z6sFIgOSl/2kBOsxTd29JYivBfVBs568Rpwoa+zcy5JxSFPSMbjmswt8L09rptiz2B0goJ/ylbuNjWu6G4j0LcUyyerBzt3JIx+NK9XCOawmZ48L1/sj8cDEAwofKZXdoMe+Obb4sEC5ORWvgbEpqmaHiE574O8=</Q><DP>hKZrexpdy0G6D5DrGoKhNb2Xk3j2tAOVCTCFgGvbzXdD2/xSDycmDr+LlX7TDheMmRBtuyFkQE3Ta05rHIwIYfW2bHDYyr+LI/tG3eMZ71rAdzMwNyUYpBTqN5XB2OCyMGZzrEBKpJktx63zYcta/zHzJkv5WbK69WqEz5LLKQs=</DP><DQ>FJ1EcsXq1g2SZRRf80Hv7A+2VD1v9eJdnIxCRLwdJc1MFtRbfiDbBDKuXWYbPRCVYYT+c9CP1JJdfCwxrjAkPwgTq17JeRIx4jIjrOpqY2sqJDTzudVSVP4jtoNq4LPI3/dlLoPiejV0I4Y3KzZDYpmMFzYGivNnqFlLZFza//8=</DQ><InverseQ>OrZJDNEE/n579n5QWcax7IpYRfKofuqlBgWthMD8stueJwKW/7hl/WcxRpoitPVi71kt6G5Da3Ev4bjSQnI0dFGIgX36qnScy5G/zL7Xp29HPtSvdPfwsoJtl1AM84hM6an3R1ZCI4TCAmwYFXO53wV6jW/gdICbSbuJRE9L1eA=</InverseQ><D>P3/hAHbJ3wfwyqgU2pAiXk8Pw7/ulYPtCleRuPFZDgH4iVsFOou2ewdTeysh60Yh2PnwrnU3TX69mJIwc8gjR++KDnjri5u83cge69rksCuOeTExmaXFj+bk42TsM/QefT68G2tL+sYdfnY+Rhy0imdGmjeMPosMqGACiH1QBksv4u+ONDegFoVY65I542ovCCBSiI0jTIwv3mPXz9OnkZJUzg4lSR47L9N12GniI8OpgQ5EgbCYuxqi0S8PHyM5qeIeUwR+wh4LVafhgd2IGVcj9qPRNvavMI0aV4+OMDnGfT17uAKnBApF5xw0fKqzO4MDM3lT0cVtE4SGU/qmfQ==</D></RSAKeyValue>', '2026-12-17T07:57:18.0834876');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Users] WHERE [Email] = N'bena@abc.vn')
BEGIN
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [FullName], [OrganizationName], [TaxCode], [Role], [PublicKeyXml], [PrivateKeyXml], [CreatedAt])
    VALUES (N'bena@abc.vn', N'AQAAAAIAAYagAAAAEGhGYouv2qW2jO3I9xgzEd+gHtQGnrJZmIkYd6tYhaUGEgjfcv9/HXFKvzgckJqyKQ==', N'Nguyễn Văn An (Đại diện Bên A)', N'Công ty TNHH Công nghệ ABC', N'0312345678', N'SideA', N'<RSAKeyValue><Modulus>yf5XkxUn37refy0N5f/maawQPXYuXMb7iSxZ4QkdA2h71n6BEL7oVRcNVXFLZ4hR4W7URWajRM850Ub99fAUNf/dfu1mn28UJ/KH0qZyDCIY9a1s4hA2QlmkA2QCs5y0KAH5mvtE2/lSjzqxPkT2crsD+5eLpD/SRO9L7fnDO3Lbv+Dovk6WGZHwwLnkfmyvdMFNRqKSrb5svLbc+FbUvyy6909Bm+g4TdSDmccnO6lsyMgheNwjeoGL9XdE2jWV4OuwXdwHIfFh/H79uDL3DMnXaqMQuaA23EpsVzJN6PgglGltAvldoD2PL183HXcGu4Wou4NnF8Cp+zZxWFDO9Q==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', N'<RSAKeyValue><Modulus>yf5XkxUn37refy0N5f/maawQPXYuXMb7iSxZ4QkdA2h71n6BEL7oVRcNVXFLZ4hR4W7URWajRM850Ub99fAUNf/dfu1mn28UJ/KH0qZyDCIY9a1s4hA2QlmkA2QCs5y0KAH5mvtE2/lSjzqxPkT2crsD+5eLpD/SRO9L7fnDO3Lbv+Dovk6WGZHwwLnkfmyvdMFNRqKSrb5svLbc+FbUvyy6909Bm+g4TdSDmccnO6lsyMgheNwjeoGL9XdE2jWV4OuwXdwHIfFh/H79uDL3DMnXaqMQuaA23EpsVzJN6PgglGltAvldoD2PL183HXcGu4Wou4NnF8Cp+zZxWFDO9Q==</Modulus><Exponent>AQAB</Exponent><P>7H1w1zfAoaYLWKYwHWELzRQje1nSSx9BJ7dbyPpxpTFMJ97yo56uIsVhkR8OWMe7XFFEA0rnv7T18pEzBTtS+1rabNK4Su0SQilIpHjPXX/+XNA9JbTMYn+zh5VEflFDUBG2kdcMpGd5+P86yRfb6kjPu1wiU8Dy8pv5Pb3tIM8=</P><Q>2qhaBiBK+a4ZQITS2qk5JO0zgfCx1ul0SUZRgxX1UNgjJRQhLKCWYjpkeGTJorSGlUZ5hXHwgQ2Rq/qrsMqYVLGuTrEuVPytAqu/IoJ0f1ZP7S6gyDqcRrp1kkEchrkdNR702DG4lOc86edDQsONE4tLNOp2jDrnlfnzAwvVHPs=</Q><DP>IZlE0d7i6FRt4j9iMJpcEdvdmqXNQc0D9b+QM8KZKM4TMsrzEBn4RYpjbTnLUQO3c8s77XfT6yGrm7XTWNfv1zQ2OiXJ9yMtZ+bzoiJj27XWjpsrRNMmAoyAFjA31fZ3qMWLebbi3eyxoJWqZW2VWfjUQps5aUrNeXh9da8pJHM=</DP><DQ>Ioj6hwMstFjCFkWkQ/L8Wo+4VeqdPBNtUXFwyGJ8d4NbsayHPNQ0TFlqqvVIP5GBvCwAX4pKcSeifWY/HdIx0xapMDad2cB61vQnYRz3p3ELeKunq1hOfIFQtoPgLIsqSMyV4VuhCqunHE5xeicGrjKO81Gg3a8kCrUKo82HoGc=</DQ><InverseQ>lhkU1YXUuT7+WdZ8F7ao6jfkjypCzpSeRSj6k/+I3iJN7vVYQF+pJusMbD21qur+WzEjBHjkb8kuubGmwNYG1bqBtOg7fTGiJPO7qy31/E9+kfUrCCRceN46p3dxI7u6GClXNEDV3axfeoN5pW8hvarl3vCV/VfjoA9Z2ijqQ28=</InverseQ><D>Un8MKUgEpv1dDbfK61qeMh5R66guuzmRVa7FboEYVmH/4dR8xegSX14w1eqVj00/k8B99XI70EiKJozGAAHzXzKGteYjeY4WP1JwYnoULhxm8T/JLnLMlkCiGbho2g5wDb7wwHlK4ERtkY25AeOMe8Mhl0mHgKeIKxtIeYL+V3KRpXTHZxaH8MX9dWnmHHJ2j4Kl9CRCgUSv/I/dnLx8yuD448WbQOiivIhxGDA8P8n1qEvZoUA9AkKS0gO6ob1L07gupC3z4CGngozP0E4e+I1xbshuswQJVmQhm/bduftVPWFHOgS9qIZGKuW7kxjETi9p8mYulBhjH0kzl6VmaQ==</D></RSAKeyValue>', '2026-12-17T07:57:18.1637373');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Users] WHERE [Email] = N'benb@xyz.vn')
BEGIN
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [FullName], [OrganizationName], [TaxCode], [Role], [PublicKeyXml], [PrivateKeyXml], [CreatedAt])
    VALUES (N'benb@xyz.vn', N'AQAAAAIAAYagAAAAEK3JkufZ+Kq0AXkJbHXKSiX8ctcj4D/ukOkuMkYOmwyvtB9AlOcmkfSxR7TbJZ95yA==', N'Trần Thị Bình (Đại diện Bên B)', N'Công ty Cổ phần Giải pháp XYZ', N'0109876543001', N'SideB', N'<RSAKeyValue><Modulus>xWx/MHaAm/jyX26gYjzX+Iu+jkSLPkl/X6bRJxgxMsucqaCw0Lb3Z8oP8p40f1rrsQyl3egPvl1c40sfCbCkpnR2j18Jg2E7k0h5QrQ6ynxzI8n79+EJI/5QLeRYhMpYLRlSh/jKJIiExaq2cavV3st2H35Ctl03oYFfccv3lOGYK3XRE22hA4+JBWAJ2sDAK1bJO35BQqJkTveJNLivOkg5zQxnwag2H0aYfcjukTC85p1gzXmPB5biC4yphh97yWI0gqNW/LMctApRnr/DfF0j0nxK4lL0Ou4QVlVYUVvma05MJspXEzMMjrYOFhkTxXQUensoHEE/GX1s4eKrmQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', N'<RSAKeyValue><Modulus>xWx/MHaAm/jyX26gYjzX+Iu+jkSLPkl/X6bRJxgxMsucqaCw0Lb3Z8oP8p40f1rrsQyl3egPvl1c40sfCbCkpnR2j18Jg2E7k0h5QrQ6ynxzI8n79+EJI/5QLeRYhMpYLRlSh/jKJIiExaq2cavV3st2H35Ctl03oYFfccv3lOGYK3XRE22hA4+JBWAJ2sDAK1bJO35BQqJkTveJNLivOkg5zQxnwag2H0aYfcjukTC85p1gzXmPB5biC4yphh97yWI0gqNW/LMctApRnr/DfF0j0nxK4lL0Ou4QVlVYUVvma05MJspXEzMMjrYOFhkTxXQUensoHEE/GX1s4eKrmQ==</Modulus><Exponent>AQAB</Exponent><P>2ebj1rjqaMU4yzV21DMiHnnbP9K7ZGNdkl8ojKCclXHk6P5FMVzlcOVptuFIlyEGstVBGm39cI2KdEnc8ixiK24wy0tkoER+ziZJAy0yEri3Zheq8hLAB1LCnHXx5kqUPAEJ+JJrzz0ljBABZWBobPZNGWg7BaXXmS9c0WGvDBM=</P><Q>5/EGJ7hv+zr2OfdCk6FN/b5lmQKmwY5twhNpJOjBCozMDZZ8Ksuk0VWUM/mLfOMQ9MbBoeYkp+1EJpPim2zoZtDGqd6OHjqBVI081gakO4BwdJmLKv7IHYw1iQsQaNY1VWx156gkLPs4cTeLVXVgtFmXvtEg4npXgljiE3DShyM=</Q><DP>MIGqhHkjjXEh5HKhYjmDxd8AhKOnnYBVKylNwIhccxQojglUY9m3JbucHd7mpuXuNM8uL/D+Mxj/EkYDDlH9BIgCCq9c1iSJSeDR7ggYlnxSL0LjhgHQh5DPy76hu88sUnM0wgXuQ/LrsdM6TFP6yw7FOPuv7+DsLqiRc/bX3cs=</DP><DQ>jH6xLcpI+rNihwZBq89fwL5eKGs0u7Ycwhyj6hmbJVrYF7r6B6pHcg4Wsc0NM18P3FWw4PLZbWcJixy1fVRhCjaYwDjxeVoTETZkjXiEbw6ED/0aEbc3XL6bhyHOlNJ8h/wlB2gQUbbzH5F3sxJgu54xjwJ6mvVkoK5ac1A6FmU=</DQ><InverseQ>fKhth71zqp2mtofUnSCGHWgjrodyHukdr59az0YWAgM3SVJoZTzE6RVpXWCegABqP9UkLc9bALozxAiT6jMhDNzchsosZFFXgfuLLTzZV+7/gqDc6kyftFYfqPFYsJ9UYX8zvDZByuqe9tRmkUglKLk9StzcMlIC4Q7GLU8i304=</InverseQ><D>umtk/qIndyBv3WVc1OaXGP78BOL8iOhl+jBPNxdE/a3+VL6Dt9HNdJf8zyBMeiWkgR5sUUob86m9WHNK7595GiTG/0LCfOiHlN/OgQomqaUyJA1KfBpmwzIVDACfBWT8Njm/EN4AItc2aGB2voeAAE0nUT2sSP9k1ICRW6c6Nb3XaDSTxK9d4Z51YVKXlFb5OUTyJ7lKod8x/u+74vatP5vpwXI7lW4PKvTl4QZMiQeybyvvOxU3wGAttjYDtHKnxChgXqMCm08xeuObwXiJXdknIOBfytR3UWK5SI6MEu1ai/8rMXk46YJeVtfS4NudGx0RzHxxsth99VySpdMNcQ==</D></RSAKeyValue>', '2026-12-17T07:57:18.2100569');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Users] WHERE [Email] = N'delta@deltatech.vn')
BEGIN
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [FullName], [OrganizationName], [TaxCode], [Role], [PublicKeyXml], [PrivateKeyXml], [CreatedAt])
    VALUES (N'delta@deltatech.vn', N'AQAAAAIAAYagAAAAEEpF2JcBy1PnUBgaVffjneRAnYod7UU+t6RWbC40tahObMovZXcqU56fymbZv4gLmA==', N'Lê Minh Đức (Đại diện Delta Tech)', N'Công ty Cổ phần Công nghệ Delta', N'0315556677', N'SideB', N'<RSAKeyValue><Modulus>wXBB78BOCbCcX9pK1HoQWNtHq+lcor7/7QgfEE6csFqyeExaHMVGmW1f+2kFXu2AFDEUiIluzpywG3lQVFO9834aWVNyEBMojeUPdL/09ovXITPSgsLOv4hjbwCIxPX2ZkEzycu4QroFnopgMNgjgbux/bSc4Hc1fE57MM75XKnjilvfjUjwskiXdyRSNLdB+vHHa3t0RtsjnyuRKWsGRi0/hFGJDXdr2jf601P1NppwzrYBSy5GZWLOqOIco/7XMx6OdckfvC6HiAG9atxLsFAiMh/sZkeEabfjHt29gZOO5CCsDLRjm+oXyCdKheCaVDaSbuPUvsHbcOyHF3EUFQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', N'<RSAKeyValue><Modulus>wXBB78BOCbCcX9pK1HoQWNtHq+lcor7/7QgfEE6csFqyeExaHMVGmW1f+2kFXu2AFDEUiIluzpywG3lQVFO9834aWVNyEBMojeUPdL/09ovXITPSgsLOv4hjbwCIxPX2ZkEzycu4QroFnopgMNgjgbux/bSc4Hc1fE57MM75XKnjilvfjUjwskiXdyRSNLdB+vHHa3t0RtsjnyuRKWsGRi0/hFGJDXdr2jf601P1NppwzrYBSy5GZWLOqOIco/7XMx6OdckfvC6HiAG9atxLsFAiMh/sZkeEabfjHt29gZOO5CCsDLRjm+oXyCdKheCaVDaSbuPUvsHbcOyHF3EUFQ==</Modulus><Exponent>AQAB</Exponent><P>2NLuQ754jCqeBJ96iYWgl6/BNLz1qCbdJ1kgKxth52jm/DBQTYTxSkVb0AX5k/Ngmzl1UrULDxheqSNq6FMLGb94hHbhFtyI72/pdZga55I4kcJKxAGXgfBqFjLMRkrB4NTSiWPwpZ2jy3lL9fj16kYOC9PRSlpL1XtPSxf+mx8=</P><Q>5GOlfFqYDvB4+h4jZolqwq4YYnCjYKyCbgv1thFn+/aUHaMzAZ60UTKt+LawCKy2R4ZNseQnTz7YBxsKtmS6gnhOxZooPZFFyXt2HiSTHQYNNRcHe4oAfcvp/pD+Ob8IrZmGOHkXROpFqgyEChFszTEHliiU6rwvntXpjLzUHks=</Q><DP>Nzo68ExyvhkY2MqaVq8PwbNFvh4nYGZNzHj6JaC65kulEjVoLuae4zEZeroa4SGLyN3w0VlF8NlfOyvHTlfgqvVHSE5TdRRFWN+jko1kxPlMqWvYyWYyZimLjA3yVDE0gwUSf2ZSZIzrrKc/vu5kDQE9EKwqUgr/5+eZweHhuzc=</DP><DQ>hPAnjCmjZta8ZEIUswN7vBPgJ7SOtJ/VT77wZ+jb0QKnFlU/REsfhD/umd2ku3fkpd9b7Bb0dqEK15/67U3Wbkke+NARajzcFToi98qsQvGZ0HQ2K8eZH6AI9N9qyywSHhJF2StKyxdeM2wTk1SvMwS9+L5oZ/Xf9iFnTz8+bN8=</DQ><InverseQ>dhVVCphcEXebVYThdLKSGTEwRZ5zr7imwAkFHx0+e8i58yHDOBXFDVdflOhtsJ4BxGPX2ztf28no1pVfq2tda3BHzDLseR4jaRV52RBckJ5lq2yfA4psrDWEcKRd3ObCg1DMFJl9F54XOGtf7Sq7JM3HyU3I8qVHkNu+w2tym8k=</InverseQ><D>Z8WnOc06kCw0158twaryFhkc6/a3AX/hn/FZaNAjcuBVGgAr339djnWEpkUC4pgau7pQv6aq0SBxwWtlUrfSEUw3KnB/omwEt4qIriNEcPc4I9G/PvLvIwUyApyQwskItHaKJ9moMfPFi/XEALAS7EgbBnXcKvcItHUN1XNThweV+CBF731BPWkX+39CK99602Xki25qInvIIxT7YlW3eXdcjOs1WmB6oBEUQeCEwco1bYOhWIJBTUkR0Bn/u7hAEhIQ2NOjZ5oyJwk/vveIoDb+JjfAYVkDnlkKnQVHVnl4S7dBxO2LztVANsLJbFJuYB6Jn4IRIp8SN4mXne+ByQ==</D></RSAKeyValue>', '2026-12-17T08:12:26.4493200');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Users] WHERE [Email] = N'omega@omegacorp.vn')
BEGIN
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [FullName], [OrganizationName], [TaxCode], [Role], [PublicKeyXml], [PrivateKeyXml], [CreatedAt])
    VALUES (N'omega@omegacorp.vn', N'AQAAAAIAAYagAAAAEEgrb7ZSHavZ+oO7ECRCOChLDoJjVqJVmuxo6ZTeAFS8CFg+nQQ6cubv9JSCSGYICw==', N'Phạm Thu Hà (Đại diện Omega Corp)', N'Công ty TNHH Thương mại & Logistics Omega', N'0401122334', N'SideA', N'<RSAKeyValue><Modulus>vRsz01Tm8mXqHRDf0YQRqJnq2BgSxoOa5xCSrut4rYQmSsGPvFAV6nhumDji2Tw5HvwcmKNSAaZk8LDrVjbrIKCWLRjFp3eEISdiElCVLLyG3Xd8dzu/FH2RcCygIXg/HMMBrYqRbReOWxDBsk27Q0s+NLu5ilpglsmcHlt9vZay3E6HyEhznGt90plGKXp/f+5zHHNLOF4xl/EpJQ5LkO+w3gQGl1P64ULRcPqTA0pwFRxipm/hb9h5RhbOha0HLXDXpmPbJYQK2ra7zUoEi2CStQ+C08B9q6xdVb2eEaBNWZWwQmJNUEiWLf2LdB5RAa5+CVzZDjlGQjci3FT3TQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', N'<RSAKeyValue><Modulus>vRsz01Tm8mXqHRDf0YQRqJnq2BgSxoOa5xCSrut4rYQmSsGPvFAV6nhumDji2Tw5HvwcmKNSAaZk8LDrVjbrIKCWLRjFp3eEISdiElCVLLyG3Xd8dzu/FH2RcCygIXg/HMMBrYqRbReOWxDBsk27Q0s+NLu5ilpglsmcHlt9vZay3E6HyEhznGt90plGKXp/f+5zHHNLOF4xl/EpJQ5LkO+w3gQGl1P64ULRcPqTA0pwFRxipm/hb9h5RhbOha0HLXDXpmPbJYQK2ra7zUoEi2CStQ+C08B9q6xdVb2eEaBNWZWwQmJNUEiWLf2LdB5RAa5+CVzZDjlGQjci3FT3TQ==</Modulus><Exponent>AQAB</Exponent><P>x5ebwxTc6dEKjYyrO0NK5Vew+PyE8Gr/g3z0kwlqXJ2JQK9ghhOYw+gVYlDHAeIYfFkaoSuydrphybiodG/Rlz3WeU9F1duB0F6lpHmRdTy3c0y8fw3CAbg+28VZSdsQNE3EK3Sdu+12M0r9CWa1HmwDq0ycW8wJbW3PfLoG1pc=</P><Q>8ozwtZ9l/+WFCrFdYaG9wpRYn7lEydZfVOtHtEwzdtvIfhrq0uriajfMyDHffG1QbJEbPeM44cSquVIVc1s0SI9VdP0g0RnUipFSj8hyWr54prDW+WtsU0PLUd6oMJh9s79hhihWr5B8mXME86eh9rs6oZRrpfVBh1ZckS4RYbs=</Q><DP>Y1/Sx8B9dVUFQhDFuI36nlGY5X8k2WcMrPTr+MF5WX9+NNyc3GSpbPECpJ6/VuqxckgTACf3hTGrOnpcNQzvd7PsMx4LET1nVs2o/0kf6RU/6YJNX50D+UM42Mdbe3A8ky4c+93mIwlKDqPJdILUrr7s3L8aIoJmNzuzUNB2UyU=</DP><DQ>mFT8OJVLslOsIvMR+udiDnqszmPFWB5S8TpzZkEVcWjHmqu9H4p1eNBixLjN64+cGxNnUI8Mgn7J2mo7HqABTjD3MupnWewnGH/8omD5sRQ/IjGeUjetaP4DDAATEbI0AFgKH//lsY3FM3qReZWmmxcr058rnKdT6HPM30FXmVE=</DQ><InverseQ>vFPOKmuxqq8do0O9YqjPWtB5zr5iw94KtIpHPFPyqP7KA1ZJKIIYI7O4OTZuWznpW69wMeb0KAiKU+RsEZr0eXBoF8ThT5NpoWETnaknf6h1CE9SFFB2r0IbbCY30IUIOSkEyGsqsJcLQJGZ1Qt9YgEszNi/E/fDQelLQOX2BlQ=</InverseQ><D>ugzvWjYn2chHIz2c1udW8Eguc1iL8F8+oaL+jbYBzsU7X0U8gwtP5JWESaN+HDhSApgMEmhsoE7y9JM7lmEFx932onvCytadWnkC1f4OJit9jJqoDC7t+dzooDJngUZq4YNCPVkdZvVMC3BbAW/Uk4qNsxgWnXX5naDRRlTBSyor4a69YvdoCovkPdxtjHdsn4cDEQo3I6tqNbOCjrKalLHCn4CM2tpB6OeMlOKIU8nJUH3mbcXpbO9eXFlE99LIvMBPzUd+dwAcGZpGhNIXmNz3h540GZO/D71Dq1vstvJmU2PEZ0HKcUQRoWkfWidATdMfqgx+nqPB7X49qWWyiQ==</D></RSAKeyValue>', '2026-12-17T08:12:26.8299994');
END

-- Lấy UserId động theo Email để bảo đảm toàn vẹn khóa ngoại dù DB đã có sẵn dữ liệu
DECLARE @AdminUserId INT = (SELECT TOP(1) [UserId] FROM [dbo].[Users] WHERE [Email] = N'admin@econtract.vn');
DECLARE @SideAUserId INT = (SELECT TOP(1) [UserId] FROM [dbo].[Users] WHERE [Email] = N'bena@abc.vn');
DECLARE @SideBUserId INT = (SELECT TOP(1) [UserId] FROM [dbo].[Users] WHERE [Email] = N'benb@xyz.vn');
DECLARE @DeltaUserId INT = (SELECT TOP(1) [UserId] FROM [dbo].[Users] WHERE [Email] = N'delta@deltatech.vn');
DECLARE @OmegaUserId INT = (SELECT TOP(1) [UserId] FROM [dbo].[Users] WHERE [Email] = N'omega@omegacorp.vn');

-- 5.2. Chèn 9 hợp đồng demo phủ đủ 7 trạng thái & đa phiên bản
IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-001')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-001', N'Hợp đồng Cung cấp Dịch vụ Bảo trì Hệ thống ERP', 120000000.00, N'VND', N'Draft', 1, N'Storage/Contracts/HD-DEMO-001-v1.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:26.9141471', '2026-12-17T08:12:26.9141471', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-002')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-002', N'Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App', 480000000.00, N'VND', N'Draft', 3, N'Storage/Contracts/HD-DEMO-002-v3.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:27.2474978', '2026-12-17T08:12:27.4409576', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-003')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-003', N'Hợp đồng Triển khai Hạ tầng Điện toán Đám mây & Bảo mật', 260000000.00, N'VND', N'PendingSign', 1, N'Storage/Contracts/HD-DEMO-003-v1.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:27.4702886', '2026-12-17T08:12:27.5241962', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-004')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-004', N'Hợp đồng Tư vấn Chuyển đổi Số & An toàn Thông tin', 350000000.00, N'VND', N'PartiallySigned', 1, N'Storage/Contracts/HD-DEMO-004-v1.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:27.5493150', '2026-12-17T08:12:27.8002397', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-005')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-005', N'Hợp đồng Cung cấp Bản quyền Phần mềm Quản trị Nhân sự HRM', 750000000.00, N'VND', N'Signed', 2, N'Storage/Contracts/HD-DEMO-005-v2.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:27.8240819', '2026-12-17T08:12:27.9837992', '2026-12-17T08:12:27.9837992');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-006')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-006', N'Hợp đồng Xuất khẩu Phần mềm & Bảo trì Nền tảng API Tích hợp', 25000.00, N'USD', N'Signed', 1, N'Storage/Contracts/HD-DEMO-006-v1.xml', @SideBUserId, @SideBUserId, @DeltaUserId, '2026-12-17T08:12:28.0169832', '2026-12-17T08:12:28.1930568', '2026-12-17T08:12:28.1930568');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-007')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-007', N'Hợp đồng Nhượng quyền Giải pháp Thanh toán Quốc tế', 18500.00, N'EUR', N'Rejected', 1, N'Storage/Contracts/HD-DEMO-007-v1.xml', @OmegaUserId, @OmegaUserId, @SideAUserId, '2026-12-17T08:12:28.2057268', '2026-12-17T08:12:28.2423639', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-008')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-008', N'Hợp đồng Thuê Thiết bị Máy chủ Dự phòng Ngắn hạn', 85000000.00, N'VND', N'Cancelled', 1, N'Storage/Contracts/HD-DEMO-008-v1.xml', @SideAUserId, @SideAUserId, @DeltaUserId, '2026-12-17T08:12:28.2542997', '2026-12-17T08:12:28.2822639', NULL);
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Contracts] WHERE [ContractId] = N'HD-DEMO-009')
BEGIN
    INSERT INTO [dbo].[Contracts] ([ContractId], [Title], [TotalValue], [Currency], [Status], [CurrentVersion], [XmlFilePath], [CreatedByUserId], [SideAUserId], [SideBUserId], [CreatedAt], [UpdatedAt], [SignedAt])
    VALUES (N'HD-DEMO-009', N'Hợp đồng Cung cấp Thiết bị Mạng & Tường lửa Doanh nghiệp', 420000000.00, N'VND', N'Tampered', 1, N'Storage/Contracts/HD-DEMO-009-v1.xml', @SideAUserId, @SideAUserId, @SideBUserId, '2026-12-17T08:12:28.3023035', '2026-12-17T08:12:28.4466497', '2026-12-17T08:12:28.4082373');
END

-- 5.3. Chèn 12 phiên bản hợp đồng (khớp 1-1 với 12 tệp XML trong Storage/Contracts/)
IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-001' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-001', 1, N'Storage/Contracts/HD-DEMO-001-v1.xml', N'22f9032496ac1acfb74f1c17c229e75dbe7c7619ce2aa95a33f438f5fea9110f', N'Khởi tạo bản nháp hợp đồng bảo trì hệ thống ERP năm tài chính mới.', @SideAUserId, '2026-12-17T08:12:26.9141471');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-002' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-002', 1, N'Storage/Contracts/HD-DEMO-002-v1.xml', N'e6f075143fb8cf85ccc9f375d6f09b1a7e86821836e9d8943b7128662e3b9323', N'Khởi tạo dự thảo v1 gửi bộ phận kỹ thuật rà soát.', @SideAUserId, '2026-12-17T08:12:27.2474978');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-002' AND [VersionNumber] = 2)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-002', 2, N'Storage/Contracts/HD-DEMO-002-v2.xml', N'baada118fb0a332a96b10f065c5d6eee0e619e3e4cf489846bf34f185ed35111', N'Bổ sung tính năng Push Notification, cập nhật giá trị lên 450 triệu và kéo dài tiến độ lên 20 tuần.', @SideAUserId, '2026-12-17T08:12:27.2979185');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-002' AND [VersionNumber] = 3)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-002', 3, N'Storage/Contracts/HD-DEMO-002-v3.xml', N'b5c512d84ff042080408dd907e4aa50b5920787cbab54a7ca25b3f9d1ffb408e', N'Hoàn thiện theo phản hồi Bên B: thêm điều khoản SLA (C5), xóa C4, cập nhật thanh toán 30 ngày và tổng giá trị 480 triệu.', @SideAUserId, '2026-12-17T08:12:27.4409576');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-003' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-003', 1, N'Storage/Contracts/HD-DEMO-003-v1.xml', N'1016f916bddacf4d1a7572898576ea3b14a30dc062f4e0d336d8c072bd95e4de', N'Khởi tạo hợp đồng triển khai hạ tầng Cloud và gửi các bên ký số.', @SideAUserId, '2026-12-17T08:12:27.4702886');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-004' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-004', 1, N'Storage/Contracts/HD-DEMO-004-v1.xml', N'fb14f7daf5416eb09fa77d05630a6f6a500c45ccd012ef1dcddb51faee96b1ec', N'Khởi tạo hợp đồng tư vấn chuyển đổi số để Bên A ký trước và chuyển Bên B ký nối tiếp.', @SideAUserId, '2026-12-17T08:12:27.5493150');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-005' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-005', 1, N'Storage/Contracts/HD-DEMO-005-v1.xml', N'b0b82d3df7fbc5a8fb8524b04e39dd775dd71210608a50b71b04c0ee0a4a2836', N'Khởi tạo phiên bản v1 cho gói bản quyền 300 người dùng.', @SideAUserId, '2026-12-17T08:12:27.8240819');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-005' AND [VersionNumber] = 2)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-005', 2, N'Storage/Contracts/HD-DEMO-005-v2.xml', N'2f68793c6458a4957797280ef5a00a06952098b198e6a27c0601e6a5b0c108d9', N'Nâng gói bản quyền từ 300 lên 500 tài khoản, bổ sung điều khoản bảo hành 24/7 và chốt giá trị 750 triệu.', @SideAUserId, '2026-12-17T08:12:27.8397788');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-006' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-006', 1, N'Storage/Contracts/HD-DEMO-006-v1.xml', N'0f566633a448f7c681a1ecad5e9662ce95030b8c7bacdd6ae3a96cd63cc54d5e', N'Khởi tạo hợp đồng tích hợp nền tảng API thanh toán bằng USD giữa XYZ (Bên A) và Delta (Bên B).', @SideBUserId, '2026-12-17T08:12:28.0169832');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-007' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-007', 1, N'Storage/Contracts/HD-DEMO-007-v1.xml', N'4cf41845031161950c5c2d1f06a6a956ea149318558d5951e28531d82d378fe9', N'Khởi tạo đề xuất hợp đồng nhượng quyền giải pháp thanh toán EUR.', @OmegaUserId, '2026-12-17T08:12:28.2057268');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-008' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-008', 1, N'Storage/Contracts/HD-DEMO-008-v1.xml', N'de5cf9a325871b03a86525d9fa025d2fb8042f0e070fdf2f41150e5a1dd7c1af', N'Khởi tạo hợp đồng thuê máy chủ dự phòng quý hiện tại.', @SideAUserId, '2026-12-17T08:12:28.2542997');
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[ContractVersions] WHERE [ContractId] = N'HD-DEMO-009' AND [VersionNumber] = 1)
BEGIN
    INSERT INTO [dbo].[ContractVersions] ([ContractId], [VersionNumber], [XmlFilePath], [FileHashSha256], [ChangeSummary], [CreatedByUserId], [CreatedAt])
    VALUES (N'HD-DEMO-009', 1, N'Storage/Contracts/HD-DEMO-009-v1.xml', N'c638f9ca9ccb0057f5fc716579185e4bf8b0494407e128f006d1b4a1715b4ce1', N'Khởi tạo hợp đồng cung cấp thiết bị mạng & tường lửa doanh nghiệp.', @SideAUserId, '2026-12-17T08:12:28.3023035');
END

-- 5.4. Chèn Nhật ký kiểm toán (AuditLogs) đầy đủ các loại hành động
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] IS NULL AND [Action] = N'Login' AND [Details] = N'Tài khoản admin@econtract.vn (Admin) đăng nhập thành công.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (NULL, @AdminUserId, N'Login', N'Tài khoản admin@econtract.vn (Admin) đăng nhập thành công.', N'::1', '2026-12-17T07:57:34.4342128');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-001' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Dịch vụ Bảo trì Hệ thống ERP'' (HD-DEMO-001), lưu tệp Storage/Contracts/HD-DEMO-001-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-001', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Dịch vụ Bảo trì Hệ thống ERP'' (HD-DEMO-001), lưu tệp Storage/Contracts/HD-DEMO-001-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:26.9141471');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-002' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App'' (HD-DEMO-002), lưu tệp Storage/Contracts/HD-DEMO-002-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-002', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Phát triển Cổng Dịch vụ Khách hàng Mobile App'' (HD-DEMO-002), lưu tệp Storage/Contracts/HD-DEMO-002-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:27.2474978');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-002' AND [Action] = N'UpdateVersion' AND [Details] = N'Cập nhật hợp đồng HD-DEMO-002 lên phiên bản v2: Bổ sung tính năng Push Notification, cập nhật giá trị lên 450 triệu và kéo dài tiến độ lên 20 tuần.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-002', @SideAUserId, N'UpdateVersion', N'Cập nhật hợp đồng HD-DEMO-002 lên phiên bản v2: Bổ sung tính năng Push Notification, cập nhật giá trị lên 450 triệu và kéo dài tiến độ lên 20 tuần.', N'127.0.0.1', '2026-12-17T08:12:27.2979185');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-002' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-002 (v2) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-002', @SideAUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-002 (v2) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:27.3480297');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-002' AND [Action] = N'Reject' AND [Details] = N'Yêu cầu chỉnh sửa (trả về Draft để tạo phiên bản mới): Đề nghị bổ sung điều khoản Cam kết chất lượng dịch vụ (SLA 99.9%), điều chỉnh giá trị gói mở rộng lên 480.000.000 VND (thanh toán 30 ngày) và bỏ điều khoản thử nghiệm nội bộ C4 không còn áp dụng.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-002', @SideBUserId, N'Reject', N'Yêu cầu chỉnh sửa (trả về Draft để tạo phiên bản mới): Đề nghị bổ sung điều khoản Cam kết chất lượng dịch vụ (SLA 99.9%), điều chỉnh giá trị gói mở rộng lên 480.000.000 VND (thanh toán 30 ngày) và bỏ điều khoản thử nghiệm nội bộ C4 không còn áp dụng.', N'127.0.0.1', '2026-12-17T08:12:27.4273774');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-002' AND [Action] = N'UpdateVersion' AND [Details] = N'Cập nhật hợp đồng HD-DEMO-002 lên phiên bản v3: Hoàn thiện theo phản hồi Bên B: thêm điều khoản SLA (C5), xóa C4, cập nhật thanh toán 30 ngày và tổng giá trị 480 triệu.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-002', @SideAUserId, N'UpdateVersion', N'Cập nhật hợp đồng HD-DEMO-002 lên phiên bản v3: Hoàn thiện theo phản hồi Bên B: thêm điều khoản SLA (C5), xóa C4, cập nhật thanh toán 30 ngày và tổng giá trị 480 triệu.', N'127.0.0.1', '2026-12-17T08:12:27.4409576');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-003' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Triển khai Hạ tầng Điện toán Đám mây & Bảo mật'' (HD-DEMO-003), lưu tệp Storage/Contracts/HD-DEMO-003-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-003', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Triển khai Hạ tầng Điện toán Đám mây & Bảo mật'' (HD-DEMO-003), lưu tệp Storage/Contracts/HD-DEMO-003-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:27.4702886');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-003' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-003 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-003', @SideAUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-003 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:27.5241962');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-004' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Tư vấn Chuyển đổi Số & An toàn Thông tin'' (HD-DEMO-004), lưu tệp Storage/Contracts/HD-DEMO-004-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-004', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Tư vấn Chuyển đổi Số & An toàn Thông tin'' (HD-DEMO-004), lưu tệp Storage/Contracts/HD-DEMO-004-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:27.5493150');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-004' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-004 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-004', @SideAUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-004 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:27.5885413');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-004' AND [Action] = N'Sign' AND [Details] = N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-004 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-004', @SideAUserId, N'Sign', N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-004 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.', N'127.0.0.1', '2026-12-17T08:12:27.8002397');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-005' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Bản quyền Phần mềm Quản trị Nhân sự HRM'' (HD-DEMO-005), lưu tệp Storage/Contracts/HD-DEMO-005-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-005', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Bản quyền Phần mềm Quản trị Nhân sự HRM'' (HD-DEMO-005), lưu tệp Storage/Contracts/HD-DEMO-005-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:27.8240819');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-005' AND [Action] = N'UpdateVersion' AND [Details] = N'Cập nhật hợp đồng HD-DEMO-005 lên phiên bản v2: Nâng gói bản quyền từ 300 lên 500 tài khoản, bổ sung điều khoản bảo hành 24/7 và chốt giá trị 750 triệu.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-005', @SideAUserId, N'UpdateVersion', N'Cập nhật hợp đồng HD-DEMO-005 lên phiên bản v2: Nâng gói bản quyền từ 300 lên 500 tài khoản, bổ sung điều khoản bảo hành 24/7 và chốt giá trị 750 triệu.', N'127.0.0.1', '2026-12-17T08:12:27.8397788');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-005' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-005 (v2) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-005', @SideAUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-005 (v2) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:27.8583807');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-005' AND [Action] = N'Sign' AND [Details] = N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-005 v2 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-005', @SideAUserId, N'Sign', N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-005 v2 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.', N'127.0.0.1', '2026-12-17T08:12:27.9089891');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-005' AND [Action] = N'Sign' AND [Details] = N'Bên B (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-005 v2 bằng RSA-SHA256. Trạng thái hiện tại: Signed.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-005', @SideBUserId, N'Sign', N'Bên B (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-005 v2 bằng RSA-SHA256. Trạng thái hiện tại: Signed.', N'127.0.0.1', '2026-12-17T08:12:27.9837992');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-006' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Xuất khẩu Phần mềm & Bảo trì Nền tảng API Tích hợp'' (HD-DEMO-006), lưu tệp Storage/Contracts/HD-DEMO-006-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-006', @SideBUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Xuất khẩu Phần mềm & Bảo trì Nền tảng API Tích hợp'' (HD-DEMO-006), lưu tệp Storage/Contracts/HD-DEMO-006-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:28.0169832');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-006' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-006 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-006', @SideBUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-006 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:28.0460163');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-006' AND [Action] = N'Sign' AND [Details] = N'Bên A (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-006 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-006', @SideBUserId, N'Sign', N'Bên A (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-006 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.', N'127.0.0.1', '2026-12-17T08:12:28.1056672');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-006' AND [Action] = N'Sign' AND [Details] = N'Bên B (delta@deltatech.vn) đã ký số hợp đồng HD-DEMO-006 v1 bằng RSA-SHA256. Trạng thái hiện tại: Signed.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-006', @DeltaUserId, N'Sign', N'Bên B (delta@deltatech.vn) đã ký số hợp đồng HD-DEMO-006 v1 bằng RSA-SHA256. Trạng thái hiện tại: Signed.', N'127.0.0.1', '2026-12-17T08:12:28.1930568');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-007' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Nhượng quyền Giải pháp Thanh toán Quốc tế'' (HD-DEMO-007), lưu tệp Storage/Contracts/HD-DEMO-007-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-007', @OmegaUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Nhượng quyền Giải pháp Thanh toán Quốc tế'' (HD-DEMO-007), lưu tệp Storage/Contracts/HD-DEMO-007-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:28.2057268');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-007' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-007 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-007', @OmegaUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-007 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:28.2269403');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-007' AND [Action] = N'Reject' AND [Details] = N'Từ chối hẳn hợp đồng (Rejected): Mức phạt vi phạm 15% vượt khung quy định tối đa 8% theo Luật Thương mại và tỷ giá thanh toán EUR chưa phù hợp chính sách nội bộ, Bên B từ chối ký kết hợp đồng này.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-007', @SideAUserId, N'Reject', N'Từ chối hẳn hợp đồng (Rejected): Mức phạt vi phạm 15% vượt khung quy định tối đa 8% theo Luật Thương mại và tỷ giá thanh toán EUR chưa phù hợp chính sách nội bộ, Bên B từ chối ký kết hợp đồng này.', N'127.0.0.1', '2026-12-17T08:12:28.2423639');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-008' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Thuê Thiết bị Máy chủ Dự phòng Ngắn hạn'' (HD-DEMO-008), lưu tệp Storage/Contracts/HD-DEMO-008-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-008', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Thuê Thiết bị Máy chủ Dự phòng Ngắn hạn'' (HD-DEMO-008), lưu tệp Storage/Contracts/HD-DEMO-008-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:28.2542997');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-008' AND [Action] = N'Cancel' AND [Details] = N'Đã hủy hợp đồng HD-DEMO-008 (v1). Lý do: Hai bên thống nhất hủy hợp đồng ngắn hạn để chuyển sang gói hạ tầng điện toán đám mây dài hạn trong quý tới.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-008', @SideAUserId, N'Cancel', N'Đã hủy hợp đồng HD-DEMO-008 (v1). Lý do: Hai bên thống nhất hủy hợp đồng ngắn hạn để chuyển sang gói hạ tầng điện toán đám mây dài hạn trong quý tới.', N'127.0.0.1', '2026-12-17T08:12:28.2822639');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-009' AND [Action] = N'Create' AND [Details] = N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Thiết bị Mạng & Tường lửa Doanh nghiệp'' (HD-DEMO-009), lưu tệp Storage/Contracts/HD-DEMO-009-v1.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-009', @SideAUserId, N'Create', N'Tạo mới hợp đồng ''Hợp đồng Cung cấp Thiết bị Mạng & Tường lửa Doanh nghiệp'' (HD-DEMO-009), lưu tệp Storage/Contracts/HD-DEMO-009-v1.xml.', N'127.0.0.1', '2026-12-17T08:12:28.3023035');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-009' AND [Action] = N'SendForSignature' AND [Details] = N'Đã gửi hợp đồng HD-DEMO-009 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-009', @SideAUserId, N'SendForSignature', N'Đã gửi hợp đồng HD-DEMO-009 (v1) đi ký (PendingSign) và khóa chỉnh sửa nội dung.', N'127.0.0.1', '2026-12-17T08:12:28.3210482');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-009' AND [Action] = N'Sign' AND [Details] = N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-009 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-009', @SideAUserId, N'Sign', N'Bên A (bena@abc.vn) đã ký số hợp đồng HD-DEMO-009 v1 bằng RSA-SHA256. Trạng thái hiện tại: PartiallySigned.', N'127.0.0.1', '2026-12-17T08:12:28.3676568');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-009' AND [Action] = N'Sign' AND [Details] = N'Bên B (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-009 v1 bằng RSA-SHA256. Trạng thái hiện tại: Signed.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-009', @SideBUserId, N'Sign', N'Bên B (benb@xyz.vn) đã ký số hợp đồng HD-DEMO-009 v1 bằng RSA-SHA256. Trạng thái hiện tại: Signed.', N'127.0.0.1', '2026-12-17T08:12:28.4082373');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] = N'HD-DEMO-009' AND [Action] = N'VerifyFailed' AND [Details] = N'Phát hiện tệp XML Storage/Contracts/HD-DEMO-009-v1.xml bị chỉnh sửa trái phép (Tampered)! Chữ ký số W3C XMLDSig không còn hợp lệ.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (N'HD-DEMO-009', @AdminUserId, N'VerifyFailed', N'Phát hiện tệp XML Storage/Contracts/HD-DEMO-009-v1.xml bị chỉnh sửa trái phép (Tampered)! Chữ ký số W3C XMLDSig không còn hợp lệ.', N'127.0.0.1', '2026-12-17T08:12:28.4466663');
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AuditLogs] WHERE [ContractId] IS NULL AND [Action] = N'ExportDbToXml' AND [Details] = N'Xuất metadata 9 hợp đồng từ SQL Server ra tệp EContractHub-DB-Export-20261217-151228.xml.')
BEGIN
    INSERT INTO [dbo].[AuditLogs] ([ContractId], [UserId], [Action], [Details], [IpAddress], [Timestamp])
    VALUES (NULL, @AdminUserId, N'ExportDbToXml', N'Xuất metadata 9 hợp đồng từ SQL Server ra tệp EContractHub-DB-Export-20261217-151228.xml.', N'127.0.0.1', '2026-12-17T08:12:28.6073034');
END
GO

PRINT N'Khởi tạo database EContractHubDB, 4 bảng và nạp đầy đủ dữ liệu demo (5 Users, 9 Contracts, 12 ContractVersions, AuditLogs) thành công!';
GO
