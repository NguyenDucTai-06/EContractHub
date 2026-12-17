using EContractHub.Data;
using EContractHub.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace EContractHub
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Nạp cấu hình riêng theo từng máy (được bỏ qua trong .gitignore để tránh đè Connection String khi git pull/push)
            builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

            // Add services to the container.
            builder.Services.AddControllersWithViews();

            // Đăng ký ASP.NET Core Data Protection (lưu khóa bền vững tại Storage/Keys/ để mã hóa PrivateKeyXml)
            var keysDir = new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "Storage", "Keys"));
            Directory.CreateDirectory(keysDir.FullName);
            builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(keysDir)
                .SetApplicationName("EContractHub");

            // Đăng ký AppDbContext với SQL Server
            builder.Services.AddDbContext<AppDbContext>(options =>
                options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

            // Đăng ký các XML & Security Services cốt lõi
            builder.Services.AddSingleton<KeyProtectionService>();
            builder.Services.AddSingleton<XmlValidationService>();
            builder.Services.AddScoped<XmlContractService>();
            builder.Services.AddScoped<XmlSignatureService>();
            builder.Services.AddSingleton<XmlDiffService>();

            // Cấu hình Cookie Authentication (phân quyền Admin, SideA, SideB)
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.LoginPath = "/Account/Login";
                    options.AccessDeniedPath = "/Account/AccessDenied";
                    options.LogoutPath = "/Account/Logout";
                    options.Cookie.Name = "EContractHub.Auth";
                    options.Cookie.HttpOnly = true;
                    options.ExpireTimeSpan = TimeSpan.FromHours(8);
                    options.SlidingExpiration = true;

                    // Trả về mã 401/403 JSON cho API calls thay vì redirect HTML
                    options.Events = new CookieAuthenticationEvents
                    {
                        OnRedirectToLogin = ctx =>
                        {
                            if (ctx.Request.Path.StartsWithSegments("/api"))
                            {
                                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                                ctx.Response.ContentType = "application/json; charset=utf-8";
                                return ctx.Response.WriteAsync("{\"success\":false,\"message\":\"Vui lòng đăng nhập để thực hiện thao tác này.\"}");
                            }
                            ctx.Response.Redirect(ctx.RedirectUri);
                            return Task.CompletedTask;
                        },
                        OnRedirectToAccessDenied = ctx =>
                        {
                            if (ctx.Request.Path.StartsWithSegments("/api"))
                            {
                                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                                ctx.Response.ContentType = "application/json; charset=utf-8";
                                return ctx.Response.WriteAsync("{\"success\":false,\"message\":\"Bạn không có quyền truy cập chức năng này.\"}");
                            }
                            ctx.Response.Redirect(ctx.RedirectUri);
                            return Task.CompletedTask;
                        }
                    };
                });

            builder.Services.AddAuthorization();

            var app = builder.Build();

            // Tự động tạo Database EContractHubDB, đồng bộ constraint & mã hóa PrivateKeyXml khi khởi động app
            DbSeeder.Seed(app.Services);
            // Tự động nạp bộ dữ liệu demo đầy đủ các trường hợp vào SQL Server & Storage/Contracts/ (chỉ chạy khi bảng Contracts đang trống)
            DemoDataSeeder.SeedAsync(app.Services).GetAwaiter().GetResult();

            if (args.Any(a => string.Equals(a, "--seed-only", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            // Global Exception Handling thân thiện cho cả API (JSON) và MVC (trang tiếng Việt)
            app.UseExceptionHandler(errorApp =>
            {
                errorApp.Run(async context =>
                {
                    var exceptionFeature = context.Features.Get<IExceptionHandlerPathFeature>();
                    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalExceptionHandler");
                    if (exceptionFeature?.Error != null)
                    {
                        logger.LogError(exceptionFeature.Error, "Lỗi không mong muốn tại {Path}", exceptionFeature.Path);
                    }

                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        context.Response.ContentType = "application/json; charset=utf-8";
                        await context.Response.WriteAsync("{\"success\":false,\"message\":\"Đã xảy ra lỗi hệ thống ngoài ý muốn. Vui lòng thử lại sau hoặc liên hệ quản trị viên.\"}");
                    }
                    else
                    {
                        context.Response.Redirect("/Home/Error");
                    }
                });
            });

            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseRouting();

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapStaticAssets();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Contract}/{action=Index}/{id?}")
                .WithStaticAssets();

            app.Run();
        }
    }
}
