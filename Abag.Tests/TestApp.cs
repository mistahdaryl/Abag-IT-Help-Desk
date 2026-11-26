using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Abag.Tests;

/// <summary>
/// Builds the real services (TicketService, Identity, EF Core) on a fresh in-memory database
/// for each test, with a small set of known users, categories and tickets.
/// </summary>
public sealed class TestApp : IDisposable
{
    private readonly ServiceProvider _root;
    private readonly IServiceScope _scope;

    public AbagDbContext Db { get; }
    public TicketService Tickets { get; }
    public UserManager<ApplicationUser> Users { get; }

    public Actor Admin { get; private set; } = null!;
    public Actor Tech1 { get; private set; } = null!;
    public Actor Tech2 { get; private set; } = null!;
    public Actor Employee { get; private set; } = null!;
    public Actor OtherEmployee { get; private set; } = null!;
    public Category Hardware { get; private set; } = null!;

    private TestApp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // Unique database name so tests never share data.
        services.AddDbContext<AbagDbContext>(o => o.UseInMemoryDatabase("test-" + Guid.NewGuid()));
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = false;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AbagDbContext>();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddScoped<AuditService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<TicketService>();

        _root = services.BuildServiceProvider();
        _scope = _root.CreateScope();
        Db = _scope.ServiceProvider.GetRequiredService<AbagDbContext>();
        Tickets = _scope.ServiceProvider.GetRequiredService<TicketService>();
        Users = _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    }

    public static async Task<TestApp> CreateAsync()
    {
        var app = new TestApp();
        await app.SeedAsync();
        return app;
    }

    private async Task SeedAsync()
    {
        var roles = _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in Roles.All) await roles.CreateAsync(new IdentityRole(r));

        Admin = await AddUser("Admin One", "admin@test.local", Roles.Administrator);
        Tech1 = await AddUser("Tech One", "tech1@test.local", Roles.Technician);
        Tech2 = await AddUser("Tech Two", "tech2@test.local", Roles.Technician);
        Employee = await AddUser("Emma Employee", "emma@test.local", Roles.Employee);
        OtherEmployee = await AddUser("Oscar Other", "oscar@test.local", Roles.Employee);

        Hardware = new Category { Name = "Hardware" };
        Db.Categories.Add(Hardware);
        Db.Categories.Add(new Category { Name = "Network" });
        await Db.SaveChangesAsync();
    }

    private async Task<Actor> AddUser(string name, string email, string role)
    {
        var u = new ApplicationUser { FullName = name, Email = email, UserName = email };
        var result = await Users.CreateAsync(u, "Passw0rd!");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        await Users.AddToRoleAsync(u, role);
        return new Actor(u.Id, name, email, role == Roles.Administrator, role == Roles.Technician);
    }

    /// <summary>Submits a ticket as the given user, like the New ticket form does.</summary>
    public Task<Ticket> SubmitAsync(Actor who, string title = "Laptop will not turn on", TicketPriority priority = TicketPriority.Medium) =>
        Tickets.CreateAsync(who, new Abag.Models.ViewModels.TicketCreateViewModel
        {
            Title = title,
            Description = "Pressed the power button, nothing happens.",
            CategoryId = Hardware.Id,
            Priority = priority
        });

    /// <summary>Reads a ticket fresh from the database (not from the change tracker).</summary>
    public Task<Ticket> ReloadAsync(int id)
    {
        Db.ChangeTracker.Clear();
        return Db.Tickets.AsNoTracking().FirstAsync(t => t.Id == id);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _root.Dispose();
    }
}
