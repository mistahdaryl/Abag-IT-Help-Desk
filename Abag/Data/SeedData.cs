using Abag.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Abag.Data;

/// <summary>
/// Creates the three roles, demo accounts, categories and sample tickets so every
/// screen has something to show. Runs only when the database has no users.
/// </summary>
public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbagDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        await db.Database.EnsureCreatedAsync();

        foreach (var role in Roles.All)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));

        // Persistent development databases must explicitly opt in to demo data.
        var config = services.GetRequiredService<IConfiguration>();
        if (!services.GetRequiredService<IHostEnvironment>().IsDevelopment() ||
            !config.GetValue("Demo:Enabled", db.Database.IsInMemory())) return;

        if (await db.Users.AnyAsync() || await db.Categories.AnyAsync()) return;

        var demoPassword = config["Demo:Password"];
        var rolePasswords = db.Database.IsInMemory() && string.IsNullOrWhiteSpace(demoPassword)
            ? await DemoPasswords.LoadLocalAsync() : new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(demoPassword))
        {
            // Local, disposable fixtures only. Never put a generated password in source or logs.
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Abag");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "demo-password.txt");
            if (!File.Exists(file))
            {
                var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)) + "aA1";
                await File.WriteAllTextAsync(file, password);
            }
            demoPassword = (await File.ReadAllTextAsync(file)).Trim();
        }

        var now = DateTime.UtcNow;

        async Task<ApplicationUser> AddUser(string name, string email, string role, string password, int daysAgo)
        {
            var u = new ApplicationUser
            {
                FullName = name, Email = email, UserName = email, EmailConfirmed = true,
                CreatedAt = now.AddDays(-daysAgo)
            };
            var result = await users.CreateAsync(u, rolePasswords.GetValueOrDefault(role, password));
            if (!result.Succeeded)
                throw new InvalidOperationException("Seeding user failed: " +
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            await users.AddToRoleAsync(u, role);
            return u;
        }

        var admin = await AddUser("System Administrator", "admin@abag.local", Roles.Administrator, demoPassword, 120);
        var maria = await AddUser("Maria Santos", "maria.santos@abag.local", Roles.Technician, demoPassword, 110);
        var jose = await AddUser("Jose Reyes", "jose.reyes@abag.local", Roles.Technician, demoPassword, 100);
        var ana = await AddUser("Ana Cruz", "ana.cruz@abag.local", Roles.Employee, demoPassword, 90);
        var mark = await AddUser("Mark Lim", "mark.lim@abag.local", Roles.Employee, demoPassword, 80);
        var liza = await AddUser("Liza Tan", "liza.tan@abag.local", Roles.Employee, demoPassword, 70);

        var cats = new[]
        {
            new Category { Name = "Hardware", Description = "Computers, monitors, keyboards and other devices" },
            new Category { Name = "Software", Description = "Installed programs, updates and licences" },
            new Category { Name = "Network", Description = "Internet, Wi-Fi, VPN and shared drives" },
            new Category { Name = "Account and Access", Description = "Logins, passwords and permissions" },
            new Category { Name = "Printer", Description = "Printing, scanning and copiers" },
            new Category { Name = "Email", Description = "Mailboxes, calendars and distribution lists" },
        };
        db.Categories.AddRange(cats);
        await db.SaveChangesAsync();
        Category Cat(string n) => cats.First(c => c.Name == n);

        // IT personnel records for the technician accounts.
        db.Technicians.AddRange(
            new Technician { UserId = maria.Id, SpecializationId = Cat("Network").Id, ContactNumber = "(032) 230-2101", Availability = Availability.Available },
            new Technician { UserId = jose.Id, SpecializationId = Cat("Hardware").Id, ContactNumber = "0917 555 2102", Availability = Availability.Busy });

        // How each resolved sample ticket was fixed (resolution records).
        var fixes = new Dictionary<string, string>
        {
            ["Outlook keeps asking for password"] = "Cached credentials were corrupted after the password change. Cleared Windows Credential Manager entries for Office and rebuilt the Outlook profile.",
            ["Laptop battery drains very fast"] = "Battery health was at 41%. Replaced the battery under warranty and set the power plan to Balanced.",
            ["Second monitor not detected"] = "The Windows update installed a generic display driver. Rolled back to the vendor driver and reconnected the DisplayPort cable.",
            ["Install Adobe Acrobat Pro"] = "Installed Acrobat Pro from the software portal and assigned a licence from the Finance pool.",
            ["Account locked after password change"] = "Unlocked the account in Active Directory and removed the old password saved on the user's phone mail app, which kept retrying.",
            ["Scanner sends to wrong email"] = "Updated the user's address in the copier's address book and cleared the cached scan profile.",
            ["Slow internet on 3rd floor"] = "Access point on the 3rd floor was falling back to 2.4 GHz after a firmware bug. Updated firmware and rebooted the switch port.",
            ["Request software: Zoom desktop app"] = "Installed the Zoom desktop client through the software portal and signed the user in with SSO.",
        };

        // (title, description, category, priority, final status, requester, technician, created hours ago)
        var samples = new (string Title, string Desc, string Cat, TicketPriority P, TicketStatus S, ApplicationUser Req, ApplicationUser? Tech, double HoursAgo)[]
        {
            ("Printer on 2nd floor not working", "The HP printer near the pantry shows 'Paper jam' but there is no paper stuck. Nobody on the floor can print.", "Printer", TicketPriority.High, TicketStatus.Open, ana, null, 3),
            ("Cannot connect to VPN from home", "VPN client says 'Authentication failed' since this morning. My password works on the website.", "Network", TicketPriority.Critical, TicketStatus.InProgress, mark, maria, 5),
            ("Request access to Finance shared folder", "I moved to the Finance team and need read/write access to \\\\fileserver\\finance.", "Account and Access", TicketPriority.Medium, TicketStatus.WaitingOnUser, liza, jose, 30),
            ("Outlook keeps asking for password", "Every few minutes Outlook pops up a password prompt. Typing the password does not help.", "Email", TicketPriority.Medium, TicketStatus.Resolved, ana, maria, 70),
            ("Laptop battery drains very fast", "Battery goes from 100% to 20% in about an hour even with only Word open.", "Hardware", TicketPriority.Low, TicketStatus.Closed, mark, jose, 200),
            ("Excel crashes when opening large files", "Excel closes without an error when I open the monthly sales report (45 MB).", "Software", TicketPriority.High, TicketStatus.InProgress, liza, jose, 20),
            ("Wi-Fi drops in conference room B", "The connection drops every 10 minutes during meetings in room B.", "Network", TicketPriority.High, TicketStatus.Open, mark, null, 1.5),
            ("New hire needs an email account", "Please create an email account for Carlo Gomez who starts on Monday in Sales.", "Email", TicketPriority.Medium, TicketStatus.Open, liza, null, 26),
            ("Second monitor not detected", "My second monitor shows 'No signal' after the Windows update yesterday.", "Hardware", TicketPriority.Medium, TicketStatus.Resolved, ana, jose, 120),
            ("Install Adobe Acrobat Pro", "I need Acrobat Pro to edit contract PDFs. Manager approved the licence.", "Software", TicketPriority.Low, TicketStatus.Closed, liza, maria, 400),
            ("Account locked after password change", "I changed my password and now I am locked out of my PC.", "Account and Access", TicketPriority.Critical, TicketStatus.Closed, mark, maria, 300),
            ("Scanner sends to wrong email", "Scan-to-email from the copier goes to my old address.", "Printer", TicketPriority.Low, TicketStatus.Resolved, ana, maria, 160),
            ("Shared calendar not updating", "The team calendar shows events from last week only.", "Email", TicketPriority.Medium, TicketStatus.InProgress, ana, maria, 48),
            ("Keyboard keys sticking", "The E and R keys stick on my desktop keyboard.", "Hardware", TicketPriority.Low, TicketStatus.Open, liza, null, 80),
            ("Slow internet on 3rd floor", "Web pages take 20+ seconds to load on the 3rd floor since Tuesday.", "Network", TicketPriority.High, TicketStatus.Resolved, mark, jose, 500),
            ("Request software: Zoom desktop app", "Please install the Zoom desktop app for client calls.", "Software", TicketPriority.Low, TicketStatus.Closed, ana, jose, 650),
        };

        foreach (var s in samples)
        {
            var created = now.AddHours(-s.HoursAgo);
            var t = new Ticket
            {
                Title = s.Title, Description = s.Desc, CategoryId = Cat(s.Cat).Id, Priority = s.P,
                Status = TicketStatus.Open, RequesterId = s.Req.Id, CreatedAt = created, UpdatedAt = created
            };
            db.Tickets.Add(t);
            await db.SaveChangesAsync();

            var clock = created;
            DateTime Step(double fraction)
            {
                // Spread events across the ticket's life without passing "now".
                clock = clock.AddHours(Math.Max(0.05, s.HoursAgo * fraction));
                if (clock > now) clock = now.AddMinutes(-1);
                return clock;
            }
            void Act(ApplicationUser who, string action, string? oldV, string? newV, DateTime when) =>
                db.TicketActivities.Add(new TicketActivity { TicketId = t.Id, ActorId = who.Id, Action = action, OldValue = oldV, NewValue = newV, CreatedAt = when });
            void Say(ApplicationUser who, string body, bool internalNote, DateTime when)
            {
                db.TicketComments.Add(new TicketComment { TicketId = t.Id, AuthorId = who.Id, Body = body, IsInternal = internalNote, CreatedAt = when });
                Act(who, internalNote ? ActivityTypes.InternalNote : ActivityTypes.Replied, null, null, when);
            }
            void Move(ApplicationUser who, TicketStatus to, DateTime when)
            {
                Act(who, ActivityTypes.StatusChanged, t.Status.ToString(), to.ToString(), when);
                t.Status = to;
                t.UpdatedAt = when;
                if (to == TicketStatus.Resolved) t.ResolvedAt = when;
                if (to == TicketStatus.Closed) t.ClosedAt = when;
            }

            Act(s.Req, ActivityTypes.Created, null, TicketStatus.Open.ToString(), created);

            if (s.Tech is not null)
            {
                var tech = s.Tech;
                var when = Step(0.05);
                t.AssignedTechnicianId = tech.Id;
                Act(tech, ActivityTypes.Claimed, null, tech.FullName, when);
                Move(tech, TicketStatus.InProgress, when);
                t.FirstResponseAt = when;
                Say(tech, "Thanks for reporting this. I'm looking into it now.", false, Step(0.05));

                if (s.S == TicketStatus.WaitingOnUser)
                {
                    Say(tech, "Checked the folder permissions with Finance. Waiting for manager approval email.", true, Step(0.1));
                    Say(tech, "Could you ask your manager to reply to this ticket approving the access?", false, Step(0.05));
                    Move(tech, TicketStatus.WaitingOnUser, clock);
                }
                if (s.S is TicketStatus.Resolved or TicketStatus.Closed)
                {
                    Say(tech, "Root cause found. Applying the fix now.", true, Step(0.2));
                    t.ResolutionSummary = fixes.GetValueOrDefault(s.Title, "Issue fixed and tested with the user.");
                    Say(tech, "Resolution: " + t.ResolutionSummary + "\n\nPlease check and let us know if the problem comes back.", false, Step(0.1));
                    Move(tech, TicketStatus.Resolved, clock);
                }
                if (s.S == TicketStatus.Closed)
                {
                    Say(s.Req, "Confirmed, it's working now. Thank you!", false, Step(0.1));
                    Move(s.Req, TicketStatus.Closed, clock);
                }
            }

            db.Notifications.Add(new Notification
            {
                UserId = s.Req.Id, TicketId = t.Id, IsRead = s.HoursAgo > 24,
                Message = $"Your ticket #{t.Id:D4} is now {StatusText(t.Status)}.", CreatedAt = t.UpdatedAt
            });
            await db.SaveChangesAsync();
        }

        db.ContactMessages.AddRange(
            new ContactMessage { Name = "Carlo Gomez", Email = "carlo.gomez@abag.local", Subject = "How do I get an account?", Message = "I'm a new hire in Sales. Do I register myself or does IT create my account?", CreatedAt = now.AddHours(-5) },
            new ContactMessage { Name = "Liza Tan", Email = "liza.tan@abag.local", Subject = "Suggestion: dark mode", Message = "The help desk works well. Could you add a dark mode for night-shift staff?", CreatedAt = now.AddDays(-2), IsRead = true });

        db.AuditLogs.Add(new AuditLog { UserId = admin.Id, UserName = admin.Email, Action = "SystemSeeded", Details = "Demo accounts, categories and sample tickets created.", CreatedAt = now });
        await db.SaveChangesAsync();
    }

    private static string StatusText(TicketStatus s) => s switch
    {
        TicketStatus.InProgress => "In Progress",
        TicketStatus.WaitingOnUser => "Waiting on User",
        _ => s.ToString()
    };
}
