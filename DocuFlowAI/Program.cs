using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddRazorPages(options =>
        {
            options.Conventions.AuthorizeFolder("/", "WorkspaceMember");
            options.Conventions.AuthorizeFolder("/Admin", "AdministratorOnly");
            options.Conventions.AllowAnonymousToPage("/Error");
            options.Conventions.AllowAnonymousToPage("/Privacy");
        });
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSession(options =>
        {
            options.IdleTimeout = TimeSpan.FromMinutes(30);
            options.Cookie.HttpOnly = true;
            options.Cookie.IsEssential = true;
        });
        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
        builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
        {
            options.SignIn.RequireConfirmedAccount = false;
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = false;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        })
        .AddRoles<IdentityRole>()
        .AddEntityFrameworkStores<AppDbContext>();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("WorkspaceMember", policy => policy.RequireRole("Admin", "User"));
            options.AddPolicy("AdministratorOnly", policy => policy.RequireRole("Admin"));
        });
        builder.Services.AddHostedService<IdentitySeedHostedService>();
        builder.Services.Configure<AzureDocumentIntelligenceOptions>(
            builder.Configuration.GetSection(AzureDocumentIntelligenceOptions.SectionName));
        builder.Services.AddSingleton<IInvoiceOcrService, AzureInvoiceOcrService>();
        builder.Services.AddScoped<AuditTrailWriter>();
        builder.Services.AddScoped<ThreeWayMatchService>();

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseRouting();
        app.UseSession();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapStaticAssets();
        app.MapRazorPages().WithStaticAssets();

        await app.RunAsync();
    }
}
