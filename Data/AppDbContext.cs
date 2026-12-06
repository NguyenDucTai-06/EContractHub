using EContractHub.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace EContractHub.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractVersion> ContractVersions => Set<ContractVersion>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 1. Bảng Users
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users", t =>
            {
                t.HasCheckConstraint("CK_Users_Role", "[Role] IN ('Admin', 'SideA', 'SideB')");
            });

            entity.HasKey(u => u.UserId);

            entity.Property(u => u.Email)
                .IsRequired()
                .HasMaxLength(255);

            entity.HasIndex(u => u.Email)
                .IsUnique();

            entity.Property(u => u.PasswordHash)
                .IsRequired()
                .HasMaxLength(500);

            entity.Property(u => u.FullName)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(u => u.OrganizationName)
                .HasMaxLength(255);

            entity.Property(u => u.TaxCode)
                .HasMaxLength(20);

            entity.Property(u => u.Role)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(u => u.PublicKeyXml)
                .IsRequired()
                .HasColumnType("nvarchar(max)");

            entity.Property(u => u.PrivateKeyXml)
                .IsRequired()
                .HasColumnType("nvarchar(max)");

            entity.Property(u => u.CreatedAt)
                .HasDefaultValueSql("GETUTCDATE()");
        });

        // 2. Bảng Contracts (chỉ lưu Metadata, không lưu nội dung điều khoản)
        modelBuilder.Entity<Contract>(entity =>
        {
            entity.ToTable("Contracts", t =>
            {
                t.HasCheckConstraint("CK_Contracts_TotalValue", "[TotalValue] > 0");
                t.HasCheckConstraint("CK_Contracts_CurrentVersion", "[CurrentVersion] >= 1");
                t.HasCheckConstraint("CK_Contracts_Status", "[Status] IN ('Draft', 'Pending', 'PendingSign', 'PartiallySigned', 'Signed', 'Rejected', 'Cancelled', 'Tampered')");
            });

            entity.HasKey(c => c.ContractId);

            entity.Property(c => c.ContractId)
                .HasMaxLength(50);

            entity.Property(c => c.Title)
                .IsRequired()
                .HasMaxLength(300);

            entity.Property(c => c.TotalValue)
                .HasPrecision(18, 2);

            entity.Property(c => c.Currency)
                .IsRequired()
                .HasMaxLength(10)
                .HasDefaultValue("VND");

            entity.Property(c => c.Status)
                .IsRequired()
                .HasMaxLength(30)
                .HasDefaultValue("Draft");

            entity.Property(c => c.CurrentVersion)
                .HasDefaultValue(1);

            entity.Property(c => c.XmlFilePath)
                .IsRequired()
                .HasMaxLength(500);

            entity.Property(c => c.CreatedAt)
                .HasDefaultValueSql("GETUTCDATE()");

            entity.Property(c => c.UpdatedAt)
                .HasDefaultValueSql("GETUTCDATE()");

            entity.HasIndex(c => c.Status);
            entity.HasIndex(c => c.CreatedAt);

            entity.HasOne(c => c.CreatedByUser)
                .WithMany(u => u.CreatedContracts)
                .HasForeignKey(c => c.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.SideAUser)
                .WithMany(u => u.SideAContracts)
                .HasForeignKey(c => c.SideAUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.SideBUser)
                .WithMany(u => u.SideBContracts)
                .HasForeignKey(c => c.SideBUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 3. Bảng ContractVersions
        modelBuilder.Entity<ContractVersion>(entity =>
        {
            entity.ToTable("ContractVersions", t =>
            {
                t.HasCheckConstraint("CK_ContractVersions_VersionNumber", "[VersionNumber] >= 1");
            });

            entity.HasKey(v => v.VersionId);

            entity.Property(v => v.ContractId)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(v => v.XmlFilePath)
                .IsRequired()
                .HasMaxLength(500);

            entity.Property(v => v.FileHashSha256)
                .HasMaxLength(128);

            entity.Property(v => v.ChangeSummary)
                .HasMaxLength(500);

            entity.Property(v => v.CreatedAt)
                .HasDefaultValueSql("GETUTCDATE()");

            entity.HasIndex(v => new { v.ContractId, v.VersionNumber })
                .IsUnique();

            entity.HasOne(v => v.Contract)
                .WithMany(c => c.Versions)
                .HasForeignKey(v => v.ContractId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(v => v.CreatedByUser)
                .WithMany(u => u.CreatedVersions)
                .HasForeignKey(v => v.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 4. Bảng AuditLogs
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");

            entity.HasKey(a => a.AuditLogId);

            entity.Property(a => a.ContractId)
                .HasMaxLength(50);

            entity.Property(a => a.Action)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(a => a.Details)
                .HasMaxLength(2000);

            entity.Property(a => a.IpAddress)
                .HasMaxLength(50);

            entity.Property(a => a.Timestamp)
                .HasDefaultValueSql("GETUTCDATE()");

            entity.HasIndex(a => a.Timestamp);
            entity.HasIndex(a => a.ContractId);

            entity.HasOne(a => a.Contract)
                .WithMany(c => c.AuditLogs)
                .HasForeignKey(a => a.ContractId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(a => a.User)
                .WithMany(u => u.AuditLogs)
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
