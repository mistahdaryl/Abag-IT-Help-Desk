# Abag: IT Help Desk and Support Ticketing System

ASP.NET Core MVC (.NET 10), Entity Framework Core, ASP.NET Core Identity.
Built from *Abag System Documentation* (SRS).

## Local development

Open Abag.sln in Visual Studio and press F5, or run the following from the repository root with a .NET SDK that targets .NET 10.

```powershell
dotnet build Abag.sln
dotnet run --project Abag --launch-profile http
```

The default http profile listens on http://localhost:5180. Without ConnectionStrings:AbagDb it uses an in-memory database. Set Demo__Enabled=false to skip the sample data in this profile.

## Presentation demo

Select **Demo** in Visual Studio and press F5, or run `dotnet run --project Abag --launch-profile Demo`. This profile always uses a fresh in-memory database and keyword triage, even when MySQL and AI credentials are configured. Restarting restores the six accounts and sample tickets.

| Role | Demo email |
|---|---|
| Administrator | admin@abag.local |
| Technician | maria.santos@abag.local |
| Technician | jose.reyes@abag.local |
| Employee | ana.cruz@abag.local |
| Employee | mark.lim@abag.local |
| Employee | liza.tan@abag.local |

The in-memory demo and local UI tests read role passwords from `%LOCALAPPDATA%\Abag\demo-roles.json` on Windows. Use a JSON object with Administrator, Technician and Employee keys. Missing roles fall back to the generated password in `%LOCALAPPDATA%\Abag\demo-password.txt`. Setting Demo__Password for both processes overrides all roles. Keep these local files private and use disposable demo passwords only. MySQL never reads the role file.

## Tests

Run `dotnet test Abag.Tests/Abag.Tests.csproj` for xUnit. For Playwright, start a fresh disposable demo app first. The following overrides prevent use of a configured MySQL database or AI key.

```powershell
dotnet run --project Abag --launch-profile http -- --ConnectionStrings:AbagDb= --Ai:ApiKey=
```

In another terminal, run `./ui-test.bat` or `dotnet run --project Abag.UiTests -- http://localhost:5180`. The suite changes data. Use Playwright Chromium or set `$env:ABAG_BROWSER_CHANNEL = "msedge"` to use installed Edge. The screenshot script uses the same URL.

## Monitor

Select any stage to see its latest recorded visit and jump to the event. Use Left/Right, Home/End, and Enter/Space. Staff moves require a separate confirmation or resolution submission. Only an administrator can reopen a closed ticket.

## AI ticket triage (optional)

On **New ticket**, the **Suggest** button proposes a category, a priority and up to 3 first steps.
With an Anthropic API key it uses Claude; without one it uses a keyword matcher and says so.
To turn on AI, run once in the `Abag` project folder (the key is stored outside the code):

```
dotnet user-secrets set "Ai:ApiKey" "<your Anthropic API key>"
```

## Documents

- `Docs/Abag_System_Documentation.docx`: the SRS (updated with the new features, setup instructions and testing)
- `Docs/Abag_Test_Cases.xlsx`: test cases, unit tests, bugs found and test runs

## Project layout

| Folder | What's in it |
|---|---|
| `Models/` | Entities (ApplicationUser, Technician, Ticket, Category, TicketComment, TicketActivity, Notification, ContactMessage, AuditLog) and view models |
| `Data/` | `AbagDbContext` (relationships, indexes, concurrency token) and `SeedData` |
| `Services/` | `TicketService` (all ticket rules), `TicketRules` (status flow BR-5/6, response targets BR-10), `TriageService` (AI suggestions), notifications, audit log |
| `Controllers/` | Account, Home (dashboards, About/Contact), Tickets, Users, Categories, Analytics, Notifications, Messages, Profile, Audit |
| `Views/` | Razor views; shared design system in `wwwroot/css/site.css`, icons bundled in `Views/Shared/_Icons.cshtml` |
| `wwwroot/js/site.js` | AJAX forms, live filtering, confirmation dialogs, toasts, dashboard loading placeholders |

## How the SRS maps to the code

| SRS | Where |
|---|---|
| 4.1 Authentication (AUTH-1..7), 5.3 lockout, password rules, 30-min sessions | `Program.cs`, `AccountController`, global `AuthorizeFilter`, `MustChangePasswordFilter` |
| 4.2 Ticket submission (TKT-1..6) | `TicketsController.Create`, `TicketService.CreateAsync`, `Views/Tickets/Create` |
| 4.3 Tracking and communication (TRK-1..6) | `TicketsController.Details`, `_FlowRail`, timeline, `TicketService.ReplyAsync/ReopenAsync` |
| 4.4 Assignment and resolution (ASG-1..6) | `TicketService.ChangeStatusAsync/ClaimAsync/AssignAsync`, `TicketRules.CanStaffMove` |
| 4.5 Dashboards (DSH-1..6) | `HomeController.Overview`, `Views/Home/_Overview` |
| 4.6 Search and filter (FLT-1..4) | `TicketsController.Index` + `_TicketList` (AJAX) |
| 4.7 Users (USR-1..6) | `UsersController` |
| 4.8 Categories (CAT-1..4) | `CategoriesController` |
| 4.9 Analytics (RPT-1..5) | `AnalyticsController` |
| 4.10 Notifications (NTF-1..5) | `NotificationService`, `NotificationsController`, toasts and confirm dialog in `site.js` |
| 5.2 Concurrent edits | `Ticket.Version` concurrency token, checked on every status/priority change |
| 5.3 Audit log | `AuditService`, `AuditController` (admins only) |

## MySQL

Pomelo is already included. Set ConnectionStrings:AbagDb via .NET user secrets for the Abag project or ConnectionStrings__AbagDb in the runtime environment. Keep credentials out of source control.

Startup calls EnsureCreatedAsync and initializes Identity roles. To seed a dedicated empty MySQL demo database, use the http development profile with Demo__Enabled=true. Seeding skips databases with existing users or categories. Existing accounts and passwords are untouched. Startup does not apply migrations. The optional db-schema.bat workflow needs EF Core design tooling and a reviewed migration baseline before use with existing databases.
