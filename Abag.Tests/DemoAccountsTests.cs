using Abag.Data;
using Abag.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Abag.Tests;

public class DemoAccountsTests
{
    [Fact]
    public async Task Development_demo_preserves_six_logins_roles_and_tickets_on_repeat_startup()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Development,
            DisableDefaults = true
        });
        var password = Guid.NewGuid().ToString("N") + "Aa1!";
        builder.Configuration["Demo:Password"] = password;
        var name = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<AbagDbContext>(o => o.UseInMemoryDatabase(name));
        builder.Services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AbagDbContext>();
        using var host = builder.Build();
        await SeedData.InitializeAsync(host.Services);
        await SeedData.InitializeAsync(host.Services);

        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Equal(6, await users.Users.CountAsync());
        Assert.True(await scope.ServiceProvider.GetRequiredService<AbagDbContext>().Tickets.AnyAsync());
        foreach (var (login, role) in new[]
        {
            ("admin", Roles.Administrator),
            ("maria.santos", Roles.Technician), ("jose.reyes", Roles.Technician),
            ("ana.cruz", Roles.Employee), ("mark.lim", Roles.Employee), ("liza.tan", Roles.Employee)
        })
        {
            var user = await users.FindByEmailAsync($"{login}@abag.local");
            Assert.NotNull(user);
            Assert.True(await users.IsInRoleAsync(user, role));
            Assert.True(await users.CheckPasswordAsync(user, password));
        }
    }
}
