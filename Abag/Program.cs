using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Keep development keys in an app-local ignored folder rather than reading
// machine-wide DPAPI keys that may have been created under another profile.
if (builder.Environment.IsDevelopment())
{
    // Avoid Windows Event Log write failures; development diagnostics go to the console.
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole();

    var keyDirectory = Path.Combine(builder.Environment.ContentRootPath, ".data-protection");
    Directory.CreateDirectory(keyDirectory);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
}

// ---------------------------------------------------------------------------
// DATABASE
// For now the app runs on an in-memory store that is re-seeded with demo data
// every time it starts (nothing is saved between runs).
//
// To switch to MySQL later (SRS 2.4):
//   1. Add the NuGet packages Pomelo.EntityFrameworkCore.MySql 9.0.0 and
//      Microsoft.EntityFrameworkCore.Design 9.0.x
//   2. Keep the connection string (it has the MySQL password) OUT of source code:
//        dotnet user-secrets set "ConnectionStrings:AbagDb" "server=localhost;port=3306;database=abag;user=root;password=..."
//   3. Replace the UseInMemoryDatabase line below with:
//        var cs = builder.Configuration.GetConnectionString("AbagDb");
//        options.UseMySql(cs, ServerVersion.AutoDetect(cs));
//   4. Run: dotnet ef migrations add InitialCreate  and  dotnet ef database update
// ---------------------------------------------------------------------------
builder.Services.AddDbContext<AbagDbContext>(options =>
    options.UseInMemoryDatabase("AbagDev"));

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        // SRS 5.3 Security
        o.Password.RequiredLength = 8;
        o.Password.RequireUppercase = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireDigit = true;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = true;
        o.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AbagDbContext>()
    .AddDefaultTokenProviders()
    .AddClaimsPrincipalFactory<AbagClaimsFactory>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "Abag.Auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromMinutes(30); // sessions expire after 30 minutes of inactivity
    o.SlidingExpiration = true;
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";

    // AJAX calls get a status code instead of an HTML redirect.
    o.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Headers["X-Requested-With"] == "XMLHttpRequest") ctx.Response.StatusCode = 401;
        else ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Headers["X-Requested-With"] == "XMLHttpRequest") ctx.Response.StatusCode = 403;
        else ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});

// Deactivated users and password resets take effect within a minute on open sessions.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

builder.Services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");

builder.Services.AddControllersWithViews(o =>
{
    // Every page requires sign-in unless marked [AllowAnonymous]; every POST needs an anti-forgery token.
    o.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    o.Filters.Add<MustChangePasswordFilter>();
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<TicketService>();

// AI triage on the New ticket page. The API key lives in user secrets, never in source code:
//   dotnet user-secrets set "Ai:ApiKey" "<your Anthropic API key>"
builder.Services.AddHttpClient("anthropic", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<TriageService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await SeedData.InitializeAsync(app.Services);

app.Run();
