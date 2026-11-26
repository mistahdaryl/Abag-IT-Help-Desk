# Abag: IT Help Desk and Support Ticketing System

ASP.NET Core MVC (.NET 10), Entity Framework Core, ASP.NET Core Identity.
Built from *Abag System Documentation* (SRS).

## Run it

1. Open `Abag.sln` in Visual Studio.
2. Press **F5** (or the green **https** button). Accept the prompt to trust the development certificate the first time.
3. The browser opens on the login page.

The app currently uses an **in-memory database** that is filled with demo data every time it starts.
Nothing is saved between runs. This is intentional while the frontend and backend are finished; MySQL comes later.

| Role          | Email                      | Password       |
|---------------|----------------------------|----------------|
| Administrator | admin@abag.local           | Admin@123      |
| Technician    | maria.santos@abag.local    | Tech@1234      |
| Technician    | jose.reyes@abag.local      | Tech@1234      |
| Employee      | ana.cruz@abag.local        | Employee@123   |
| Employee      | mark.lim@abag.local        | Employee@123   |
| Employee      | liza.tan@abag.local        | Employee@123   |

## Tests

| What | How to run | Result |
|---|---|---|
| **Unit tests** (`Abag.Tests`, xUnit, 58 tests): business rules, ticket service, validation, AI triage | `test.bat`, or Test → Test Explorer in Visual Studio (stop the app first) | 58 / 58 pass |
| **UI tests** (`Abag.UiTests`, Playwright, 60 test cases): every role, end to end in a real browser | start the app (F5), then `ui-test.bat` | 60 / 60 pass |

Every test case, test run and bug found is documented in `Docs/Abag_Test_Cases.xlsx`.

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

## Switching to MySQL later

1. Add NuGet packages `Pomelo.EntityFrameworkCore.MySql` **9.0.0** and `Microsoft.EntityFrameworkCore.Design` **9.0.x**
   (keep every EF Core package on 9.x: Pomelo has no EF Core 10 build).
2. Store the connection string in **user secrets**, not in `appsettings.json` (it contains the MySQL password):
   ```
   dotnet user-secrets set "ConnectionStrings:AbagDb" "server=localhost;port=3306;database=abag;user=root;password=<your password>"
   ```
3. In `Program.cs` replace `options.UseInMemoryDatabase("AbagDev")` with
   ```csharp
   var cs = builder.Configuration.GetConnectionString("AbagDb");
   options.UseMySql(cs, ServerVersion.AutoDetect(cs));
   ```
4. In `Data/SeedData.cs` replace `EnsureCreatedAsync()` with `MigrateAsync()`.
5. `dotnet ef migrations add InitialCreate` then `dotnet ef database update`.

## Secrets and pushing to GitHub

- No real passwords, API keys or connection strings are stored in this repository.
- The Anthropic API key and the MySQL connection string go in **user secrets**
  (`%APPDATA%\Microsoft\UserSecrets\abag-helpdesk-7f3c2a\secrets.json`), which is outside the project folder and never committed.
  In Visual Studio: right-click the **Abag** project → **Manage User Secrets**.
- The demo account passwords (`Admin@123`, etc.) are made-up sample data for the demo only. Don't reuse them for anything real,
  and change or remove them before putting the app on a public server.
