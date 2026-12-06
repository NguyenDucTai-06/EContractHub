using EContractHub.Data;
using EContractHub.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace EContractHub
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.
            builder.Services.AddControllersWithViews();

            // Đăng ký AppDbContext với SQL Server
            builder.Services.AddDbContext<AppDbContext>(options =>
                options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

            // Đăng ký các XML Services cốt lõi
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

            // Tự động tạo Database EContractHubDB và seed 3 tài khoản mẫu khi khởi động app
            DbSeeder.Seed(app.Services);

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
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
