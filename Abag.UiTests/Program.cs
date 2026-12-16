// =============================================================================
// Abag UI tests (Playwright)
// Drives a real Chromium browser through the running app as each role and checks
// what the user sees. Start the Abag app first (F5 in Visual Studio), then run
// this project. Every test case prints Expected / Actual / PASS or FAIL, and the
// full results are saved to TestResults\ui-test-results.csv.
//
// The app uses an in-memory database that is re-seeded on every start, so run
// these against a freshly started app for repeatable results.
// =============================================================================
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

var baseUrl = args.Length > 0 ? args[0].TrimEnd('/') : "http://localhost:5180";
var headless = !args.Contains("--headed");
var demoPassword = Environment.GetEnvironmentVariable("Demo__Password");
var rolePasswords = new Dictionary<string, string>();
if (string.IsNullOrWhiteSpace(demoPassword))
{
    var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Abag", "demo-password.txt");
    if (!new Uri(baseUrl).IsLoopback || !File.Exists(file))
        throw new InvalidOperationException("Start a local development demo or set Demo__Password for the test fixture.");
    demoPassword = (await File.ReadAllTextAsync(file)).Trim();
    rolePasswords = await Abag.Data.DemoPasswords.LoadLocalAsync();
}
var anaPassword = rolePasswords.GetValueOrDefault("Employee", demoPassword);
var mariaPassword = rolePasswords.GetValueOrDefault("Technician", demoPassword);
var adminPassword = rolePasswords.GetValueOrDefault("Administrator", demoPassword);
var testPassword = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)) + "aA1";
var stamp = DateTime.Now.ToString("HHmmss");
var resultsDir = Path.Combine(AppContext.BaseDirectory, "TestResults");
Directory.CreateDirectory(resultsDir);

var results = new List<(string Id, string Module, string Title, string Expected, string Actual, bool Pass)>();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    Headless = headless,
    Channel = Environment.GetEnvironmentVariable("ABAG_BROWSER_CHANNEL")
});
var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1280, Height = 900 } });
context.SetDefaultTimeout(10000);
SetDefaultExpectTimeout(10000);
var page = await context.NewPageAsync();  // reassigned in screenshot mode

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

// Runs one test case. Any exception (timeout, failed expectation) counts as FAIL and
// is recorded as the actual result; the run continues with the next case.
async Task Test(string id, string module, string title, string expected, Func<Task<string>> body)
{
    string actual;
    bool pass;
    try
    {
        actual = await body();
        pass = true;
    }
    catch (Exception ex)
    {
        actual = "ERROR: " + Regex.Replace(ex.Message.Split('\n')[0], @"\s+", " ");
        pass = false;
        try { await page.ScreenshotAsync(new() { Path = Path.Combine(resultsDir, $"{id}-fail.png") }); } catch { }
    }
    results.Add((id, module, title, expected, actual, pass));
    Console.ForegroundColor = pass ? ConsoleColor.Green : ConsoleColor.Red;
    Console.WriteLine($"{id} [{module}] {title}");
    Console.ResetColor();
    Console.WriteLine($"Expected: {expected}");
    Console.WriteLine($"Actual: {actual}");
    Console.WriteLine($"Result: {(pass ? "PASS" : "FAIL")}");
    Console.WriteLine();
}

// Throws when a check fails, with a message that becomes the "actual" result.
void Check(bool condition, string failure)
{
    if (!condition) throw new Exception(failure);
}

async Task Login(string email, string password)
{
    await page.GotoAsync($"{baseUrl}/Account/Login");
    if (!page.Url.Contains("/Account/Login")) { await Logout(); await page.GotoAsync($"{baseUrl}/Account/Login"); }
    await page.FillAsync("#Email", email);
    await page.FillAsync("#Password", password);
    await page.ClickAsync("button:has-text('Log in')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
}

async Task Logout()
{
    var btn = page.Locator("form[action='/Account/Logout'] button").First;
    if (await btn.CountAsync() == 0) { await page.GotoAsync($"{baseUrl}/"); }
    if (await btn.CountAsync() == 0) return;
    await btn.ClickAsync();
    await page.WaitForURLAsync(new Regex("/Account/Login"));
}

async Task<string> LastToast()
{
    var toast = page.Locator(".toast span").Last;
    await toast.WaitForAsync();
    return (await toast.TextContentAsync() ?? "").Trim();
}

async Task ConfirmDialog()
{
    var ok = page.Locator("#confirm-dialog #confirm-ok");
    await ok.WaitForAsync();
    await ok.ClickAsync();
}

async Task<string> CurrentStatus() =>
    (await page.Locator(".flow-step.is-current .flow-label").TextContentAsync() ?? "").Trim();

int TicketIdFromUrl() => int.Parse(Regex.Match(page.Url, @"/Tickets/Details/(\d+)").Groups[1].Value);

const string Ana = "ana.cruz@abag.local";
const string Maria = "maria.santos@abag.local";
const string Admin = "admin@abag.local";

if (args.Contains("--check-demo") && new Uri(baseUrl).IsLoopback)
{
    foreach (var (email, password) in new[]
    {
        (Admin, adminPassword), (Maria, mariaPassword), ("jose.reyes@abag.local", mariaPassword),
        (Ana, anaPassword), ("mark.lim@abag.local", anaPassword), ("liza.tan@abag.local", anaPassword)
    })
    {
        await Login(email, password);
        await Expect(page.Locator("form[action='/Account/Logout']").First).ToBeAttachedAsync();
        await Logout();
        Console.WriteLine($"Demo login passed: {email}");
    }
    return 0;
}

var newTicketTitle = $"UI test projector {stamp}";
var newTicketId = 0;
var regEmail = $"ui.user.{stamp}@abag.local";
var lockEmail = $"ui.lock.{stamp}@abag.local";
var techEmail = $"ui.tech.{stamp}@abag.local";
var deleteEmail = $"ui.delete.{stamp}@abag.local";
var contactSubject = $"UI test message {stamp}";
var categoryName = $"Phones {stamp}";
string tempPassword = "";

// ---------------------------------------------------------------------------
// Screenshot mode: `dotnet run -- <url> --screenshots` saves the key screens for
// the presentation to TestResults\screens and runs no tests.
// ---------------------------------------------------------------------------
if (args.Contains("--screenshots"))
{
    var dir = Path.Combine(resultsDir, "screens");
    Directory.CreateDirectory(dir);
    var shot = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 } });
    page = await shot.NewPageAsync();
    async Task Snap(string name) { await page.WaitForTimeoutAsync(600); await page.ScreenshotAsync(new() { Path = Path.Combine(dir, name + ".png") }); Console.WriteLine("saved " + name); }

    await page.GotoAsync($"{baseUrl}/Account/Login");
    await Snap("01-login");

    await Login(Ana, anaPassword);
    await page.Locator(".stat").First.WaitForAsync();
    await Snap("02-employee-home");
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.FillAsync("#Title", "Projector in Room 301 shows no signal");
    await page.FillAsync("#Description", "The ceiling projector shows 'No signal' when I connect my laptop by HDMI. Class starts at 3 PM.");
    await page.ClickAsync("[data-triage-run]");
    await page.Locator(".triage-result button").WaitForAsync();
    await page.Locator(".triage").ScrollIntoViewIfNeededAsync();
    await Snap("03-new-ticket-ai");
    await page.GotoAsync($"{baseUrl}/Tickets/Details/9");
    await Snap("04-employee-resolved-ticket");

    await Login(Maria, mariaPassword);
    await page.GotoAsync($"{baseUrl}/Tickets");
    await Snap("05-technician-queue");
    await page.GotoAsync($"{baseUrl}/Tickets/Details/2");
    await Snap("06-technician-workspace");

    await Login(Admin, adminPassword);
    await page.Locator(".stat").First.WaitForAsync();
    await Snap("07-admin-dashboard");
    await page.GotoAsync($"{baseUrl}/Analytics");
    await Snap("08-analytics");
    await page.GotoAsync($"{baseUrl}/Users");
    await Snap("09-users");
    await page.GotoAsync($"{baseUrl}/Home/About");
    await Snap("10-about");
    // Nov 2026 UI update: role-specific Home pages, light and dark
    await Login(Maria, mariaPassword);
    await page.Locator(".state-box").First.WaitForAsync();
    await Snap("11-technician-home-light");
    await page.ClickAsync("[data-theme-toggle]");
    await Snap("12-technician-home-dark");
    await page.GotoAsync($"{baseUrl}/Tickets/Details/2");
    await Snap("13-technician-ticket-dark");
    await page.ClickAsync("[data-theme-toggle]");
    await Login(Ana, anaPassword);
    await page.Locator(".state-box").First.WaitForAsync();
    await Snap("14-employee-home");
    await page.GotoAsync($"{baseUrl}/Tickets?status=all");
    await Snap("15-employee-my-tickets");
    await shot.CloseAsync();
    return 0;
}

// ---------------------------------------------------------------------------
// 1. Public pages (not logged in)
// ---------------------------------------------------------------------------

await Test("TC01", "About/Contact", "About page opens without logging in",
    "About page shows the app description and all 5 team members", async () =>
{
    await page.GotoAsync($"{baseUrl}/Home/About");
    await Expect(page.Locator("h1")).ToContainTextAsync("IT Help Desk");
    var members = await page.Locator(".team li").CountAsync();
    Check(members == 5, $"{members} team members shown");
    return $"About page shown with {members} team members";
});

await Test("TC02", "About/Contact", "Contact form validation",
    "Submitting an empty contact form shows 4 error messages", async () =>
{
    await page.GotoAsync($"{baseUrl}/Home/About");
    await page.FillAsync("#Form_Name", "");
    await page.FillAsync("#Form_Email", "");
    await page.ClickAsync("button:has-text('Send message')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var errors = await page.Locator(".field-validation-error").AllTextContentsAsync();
    Check(errors.Count == 4, $"{errors.Count} errors: {string.Join(" | ", errors)}");
    return string.Join(" | ", errors);
});

await Test("TC03", "About/Contact", "Send a contact message",
    "Valid message is saved and a thank-you message appears", async () =>
{
    await page.GotoAsync($"{baseUrl}/Home/About");
    await page.FillAsync("#Form_Name", "UI Tester");
    await page.FillAsync("#Form_Email", "ui.tester@example.com");
    await page.FillAsync("#Form_Subject", contactSubject);
    await page.FillAsync("#Form_Message", "Sent by the automated UI test.");
    await page.ClickAsync("button:has-text('Send message')");
    var toast = await LastToast();
    Check(toast.Contains("Thanks"), toast);
    return toast;
});

await Test("TC04", "General", "Unknown page shows a friendly 404",
    "Page not found screen with a link home", async () =>
{
    var response = await page.GotoAsync($"{baseUrl}/this-page-does-not-exist");
    await Expect(page.Locator("h1")).ToHaveTextAsync("Page not found");
    Check(response?.Status == 404, $"HTTP {response?.Status}");
    return "404 - Page not found";
});

await Test("TC05", "Login", "Protected page redirects to login",
    "Opening /Tickets while logged out goes to the login page", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets");
    Check(page.Url.Contains("/Account/Login"), page.Url);
    return "Redirected to " + new Uri(page.Url).PathAndQuery;
});

await Test("TC06", "Login", "Empty login form",
    "Shows 'Enter your email address.' and 'Enter your password.'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Account/Login");
    await page.ClickAsync("button:has-text('Log in')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var errors = string.Join(" | ", await page.Locator(".field-validation-error").AllTextContentsAsync());
    Check(errors.Contains("Enter your email address.") && errors.Contains("Enter your password."), errors);
    return errors;
});

await Test("TC07", "Login", "Wrong password",
    "Shows 'Incorrect email or password.' and stays on login", async () =>
{
    await Login(Ana, "WrongPass1");
    var msg = (await page.Locator(".auth-login-panel .validation-summary-errors").TextContentAsync() ?? "").Trim();
    Check(msg.Contains("Incorrect email or password."), msg);
    Check(page.Url.Contains("/Account/Login"), page.Url);
    return msg;
});

// ---------------------------------------------------------------------------
// 2. Registration and account security
// ---------------------------------------------------------------------------

await Test("TC08", "Register", "Weak password is rejected",
    "Password rule message is shown", async () =>
{
    await page.GotoAsync($"{baseUrl}/Account/Register");
    await page.FillAsync("#FullName", "Weak Password");
    await page.FillAsync("#Email", $"weak.{stamp}@abag.local");
    await page.FillAsync("#Password", "abc");
    await page.FillAsync("#ConfirmPassword", "abc");
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var err = (await page.Locator(".auth-register-panel [data-valmsg-for='Password']").TextContentAsync() ?? "").Trim();
    Check(err.Length > 0, "no password error shown");
    return err;
});

await Test("TC09", "Register", "Email already registered",
    "Shows 'An account with this email already exists.'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Account/Register");
    await page.FillAsync("#FullName", "Duplicate Ana");
    await page.FillAsync("#Email", Ana);
    await page.FillAsync("#Password", testPassword);
    await page.FillAsync("#ConfirmPassword", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var text = await page.Locator("form.form").InnerTextAsync();
    Check(text.Contains("An account with this email already exists."), "message not found");
    var count = Regex.Matches(text, "An account with this email already exists").Count;
    Check(count == 1, $"message shown {count} times");
    return "An account with this email already exists. (shown once)";
});

await Test("TC10", "Register", "Register a new employee",
    "Account is created, user is logged in as Employee and sees 'My tickets'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Account/Register");
    await page.FillAsync("#FullName", "Ursula Tester");
    await page.FillAsync("#Email", regEmail);
    await page.FillAsync("#Password", testPassword);
    await page.FillAsync("#ConfirmPassword", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForURLAsync($"{baseUrl}/");
    Check(await page.Locator("nav.rail a[href='/Tickets']:has-text('My tickets')").CountAsync() == 1, "no My tickets menu");
    Check(await page.Locator("nav.rail a[href='/Users']").CountAsync() == 0, "admin menu visible");
    return "Logged in as Employee, menu shows My tickets";
});

await Test("TC11", "Login", "Log out",
    "Returns to login; going back to /Tickets asks to log in again", async () =>
{
    await Logout();
    await page.GotoAsync($"{baseUrl}/Tickets");
    Check(page.Url.Contains("/Account/Login"), page.Url);
    return "Logged out and protected page redirects to login";
});

await Test("TC12", "Login", "Account lockout after 5 failed attempts",
    "5th wrong password locks the account; even the right password is refused", async () =>
{
    await page.GotoAsync($"{baseUrl}/Account/Register");
    await page.FillAsync("#FullName", "Lock Tester");
    await page.FillAsync("#Email", lockEmail);
    await page.FillAsync("#Password", testPassword);
    await page.FillAsync("#ConfirmPassword", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForURLAsync($"{baseUrl}/");
    await Logout();
    for (var i = 0; i < 5; i++) await Login(lockEmail, "Wrong" + i + "abc");
    await Login(lockEmail, testPassword);
    var msg = (await page.Locator(".auth-login-panel .validation-summary-errors").TextContentAsync() ?? "").Trim();
    Check(msg.Contains("locked"), msg);
    return msg;
});

// ---------------------------------------------------------------------------
// 3. Employee: submit and track tickets
// ---------------------------------------------------------------------------

await Test("TC13", "Login", "Employee login",
    "Home page greets Ana and shows her ticket figures", async () =>
{
    await Login(Ana, anaPassword);
    await Expect(page.Locator(".hero h1")).ToContainTextAsync("Ana");
    await page.Locator(".stat").First.WaitForAsync();
    var cards = await page.Locator(".stat").CountAsync();
    Check(cards == 4, $"{cards} stat cards");
    return $"Greeting shown, {cards} stat cards loaded";
});

await Test("TC14", "Access control", "Employee cannot open admin pages",
    "/Users shows Access denied", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users");
    await Expect(page.Locator("h1")).ToHaveTextAsync("Access denied");
    return "Access denied";
});

await Test("TC15", "Access control", "Employee cannot open someone else's ticket",
    "Typing another employee's ticket address shows Access denied", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Details/2"); // seeded ticket of Mark Lim
    await Expect(page.Locator("h1")).ToHaveTextAsync("Access denied");
    return "Access denied for ticket #0002";
});

await Test("TC16", "Tickets", "New ticket: empty form",
    "Shows an error for subject, category, priority and description", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.ClickAsync("button:has-text('Submit ticket')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var errors = await page.Locator(".field-validation-error").AllTextContentsAsync();
    Check(errors.Count == 4, $"{errors.Count} errors: {string.Join(" | ", errors)}");
    return string.Join(" | ", errors);
});

await Test("TC17", "Tickets", "Subject character counter",
    "Typing 10 characters shows '10 / 150'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.FillAsync("#Title", "0123456789");
    var counter = (await page.Locator("#title-count").TextContentAsync() ?? "").Trim();
    Check(counter == "10 / 150", counter);
    return counter;
});

await Test("TC18", "AI triage", "Suggest with too little text",
    "Shows 'Write a subject and a short description first'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.ClickAsync("[data-triage-run]");
    var toast = await LastToast();
    Check(toast.Contains("Write a subject"), toast);
    return toast;
});

await Test("TC19", "AI triage", "Suggest category and priority",
    "Suggests Hardware for a projector problem; 'Use this suggestion' fills the form", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.FillAsync("#Title", newTicketTitle);
    await page.FillAsync("#Description", "The ceiling projector shows no signal over HDMI. Class starts at 3 PM.");
    await page.ClickAsync("[data-triage-run]");
    await page.Locator(".triage-result button:has-text('Use this suggestion')").ClickAsync();
    var category = await page.Locator("#CategoryId option:checked").TextContentAsync();
    var priority = await page.Locator("input[name=Priority]:checked").GetAttributeAsync("value");
    var source = await page.Locator(".triage-source").TextContentAsync();
    Check(category == "Hardware", $"category {category}");
    Check(priority is "High" or "Critical" or "Medium" or "Low", "no priority chosen");
    return $"{source}: {category}, {priority}";
});

await Test("TC20", "Tickets", "Submit a valid ticket",
    "Opens the new ticket with status Open and a confirmation with its number", async () =>
{
    await page.ClickAsync("button:has-text('Submit ticket')");
    await page.WaitForURLAsync(new Regex(@"/Tickets/Details/\d+"));
    newTicketId = TicketIdFromUrl();
    var toast = await LastToast();
    var status = await CurrentStatus();
    Check(status == "Open", status);
    Check(toast.Contains($"#{newTicketId:D4}"), toast);
    return $"{toast} Status: {status}";
});

await Test("TC21", "Tickets", "New ticket appears in My tickets",
    "My tickets list contains the new ticket", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets");
    await Expect(page.Locator(".tc-title").First).ToBeVisibleAsync();
    var titles = await page.Locator(".tc-title").AllTextContentsAsync();
    Check(titles.Any(t => t.Contains(newTicketTitle)), "not in list");
    return $"Found among {titles.Count} tickets";
});

await Test("TC22", "Search", "Live search without page reload",
    "Typing in search updates the list and the address bar, without a reload", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets");
    await page.EvaluateAsync("window.__noReload = true");
    await page.FillAsync("#q", stamp);
    await page.WaitForURLAsync(new Regex("q=" + stamp));
    await Expect(page.Locator(".tc-title")).ToHaveCountAsync(1);
    var stillSamePage = await page.EvaluateAsync<bool>("window.__noReload === true");
    Check(stillSamePage, "page reloaded");
    return "1 matching ticket, no reload";
});

await Test("TC23", "Search", "Search with no matches",
    "Shows the 'No tickets found' empty state", async () =>
{
    await page.FillAsync("#q", "zzzz-no-such-ticket");
    await Expect(page.Locator(".empty h3")).ToHaveTextAsync("No tickets found");
    return "No tickets found";
});

await Test("TC24", "Search", "Filter by status",
    "Choosing 'Resolved' shows only resolved tickets", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets");
    await page.SelectOptionAsync("#status", "Resolved");
    await page.WaitForURLAsync(new Regex("status=Resolved"));
    await page.Locator(".ticket-card").First.WaitForAsync();
    var cards = await page.Locator(".ticket-card").CountAsync();
    var resolved = await page.Locator(".ticket-card .tc-top .badge.st-resolved").CountAsync();
    Check(cards > 0 && cards == resolved, $"{resolved} of {cards} are Resolved");
    return $"{cards} tickets, all Resolved";
});

await Test("TC25", "Tickets", "Requester reopens a resolved ticket",
    "Confirmation dialog appears; ticket goes back to Open", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Details/4"); // seeded: Ana's resolved Outlook ticket
    await page.ClickAsync("button:has-text('Reopen ticket')");
    await ConfirmDialog();
    var toast = await LastToast();
    await Expect(page.Locator(".flow-step.is-current .flow-label")).ToHaveTextAsync("Open");
    return toast;
});

// ---------------------------------------------------------------------------
// 4. Technician: claim, work on and resolve the ticket
// ---------------------------------------------------------------------------

await Test("TC26", "Technician", "My queue shows urgent tickets first",
    "First ticket in the queue is Critical or High priority", async () =>
{
    await Login(Maria, mariaPassword);
    await page.GotoAsync($"{baseUrl}/Tickets");
    var first = page.Locator(".ticket-card").First;
    var cls = await first.GetAttributeAsync("class") ?? "";
    Check(cls.Contains("pr-critical") || cls.Contains("pr-high"), cls);
    return "First card: " + (await first.Locator(".tc-title").TextContentAsync());
});

await Test("TC27", "Technician", "Claim an unassigned ticket",
    "Ticket becomes assigned to Maria Santos", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Details/{newTicketId}");
    await page.ClickAsync("button:has-text('Claim ticket')");
    var toast = await LastToast();
    await Expect(page.Locator(".props")).ToContainTextAsync("Maria Santos");
    return toast;
});

await Test("MON1", "Monitor", "Inspect a reachable stage and cancel a move",
    "No status change or page reload", async () =>
{
    await page.EvaluateAsync("window.__monitor = true");
    await page.ClickAsync(".st-inprogress .flow-btn");
    await Expect(page.Locator("#stage-info")).ToContainTextAsync("No recorded visit");
    await page.ClickAsync("button[aria-label='Move ticket to In Progress']");
    await Expect(page.Locator("#confirm-dialog")).ToBeVisibleAsync();
    await page.Keyboard.PressAsync("Escape");
    await Expect(page.Locator(".flow-btn[aria-current=step]")).ToHaveTextAsync(new Regex("Open"));
    Check(await page.EvaluateAsync<bool>("window.__monitor === true"), "page reloaded");
    return "Inspection and cancellation preserved Open";
});

await Test("TC28", "Technician", "Change status on the Flow Rail without reload",
    "Status becomes In Progress, page is not reloaded", async () =>
{
    await page.EvaluateAsync("window.__noReload = true");
    await page.ClickAsync("button[aria-label='Move ticket to In Progress']");
    await ConfirmDialog();
    var toast = await LastToast();
    await Expect(page.Locator(".flow-step.is-current .flow-label")).ToHaveTextAsync("In Progress");
    Check(await page.EvaluateAsync<bool>("window.__noReload === true"), "page reloaded");
    return toast;
});

await Test("TC29", "Technician", "Public reply",
    "Reply appears on the timeline marked IT", async () =>
{
    await page.FillAsync("#reply-body", "Which laptop do you use?");
    await page.ClickAsync(".composer button:has-text('Send')");
    var toast = await LastToast();
    await Expect(page.Locator(".tl-msg.is-staff").Last).ToContainTextAsync("Which laptop do you use?");
    return toast;
});

await Test("TC30", "Technician", "Internal note",
    "Note appears with 'Internal note · staff only'", async () =>
{
    await page.ClickAsync(".seg-tabs label:has-text('Internal note')");
    await page.FillAsync("#reply-body", "Check the HDMI wall plate first.");
    await page.ClickAsync(".composer button:has-text('Send')");
    await LastToast();
    var note = page.Locator(".tl-msg.is-note").Last;
    await Expect(note).ToContainTextAsync("staff only");
    return "Internal note shown with staff-only label";
});

await Test("TC31", "Technician", "Ask the requester for information",
    "Status becomes Waiting on User", async () =>
{
    await page.ClickAsync("button[aria-label='Move ticket to Waiting on User']");
    await ConfirmDialog();
    await Expect(page.Locator(".flow-step.is-current .flow-label")).ToHaveTextAsync("Waiting on User");
    return "Waiting on User";
});

// ---------------------------------------------------------------------------
// 5. Employee follows up
// ---------------------------------------------------------------------------

await Test("TC32", "Notifications", "Requester is notified",
    "Bell shows unread count and the list mentions the ticket", async () =>
{
    await Login(Ana, anaPassword);
    var bell = (await page.Locator(".bell-count").TextContentAsync() ?? "").Trim();
    await page.GotoAsync($"{baseUrl}/Notifications");
    var list = await page.Locator(".notes").InnerTextAsync();
    Check(list.Contains($"#{newTicketId:D4}"), "ticket not mentioned");
    return $"Bell shows {bell} unread; ticket #{newTicketId:D4} listed";
});

await Test("TC33", "Tickets", "Internal notes are hidden from the requester",
    "Ana sees the public reply but not the internal note", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Details/{newTicketId}");
    var body = await page.Locator("main").InnerTextAsync();
    Check(body.Contains("Which laptop do you use?"), "public reply missing");
    Check(!body.Contains("HDMI wall plate"), "internal note visible!");
    Check(await page.Locator(".flow-actions, form[action*='/ChangeStatus/']").CountAsync() == 0, "employee can change status");
    return "Public reply visible, internal note hidden, no status buttons";
});

await Test("TC34", "Tickets", "Requester reply moves ticket back to In Progress",
    "After Ana replies, status is In Progress", async () =>
{
    await page.FillAsync("#reply-body", "It's a Dell Latitude 5440.");
    await page.ClickAsync(".composer button:has-text('Send')");
    var toast = await LastToast();
    await Expect(page.Locator(".flow-step.is-current .flow-label")).ToHaveTextAsync("In Progress");
    return toast;
});

// ---------------------------------------------------------------------------
// 6. Technician resolves
// ---------------------------------------------------------------------------

await Test("TC35", "Resolution", "Resolution summary is required",
    "Clicking Mark resolved with an empty box keeps the dialog open and the status unchanged", async () =>
{
    await Login(Maria, mariaPassword);
    await page.GotoAsync($"{baseUrl}/Tickets/Details/{newTicketId}");
    await page.ClickAsync("button[aria-label='Move ticket to Resolved']");
    await page.ClickAsync("#resolve-dialog button:has-text('Mark resolved')");
    await page.WaitForTimeoutAsync(800);
    Check(await page.Locator("#resolve-dialog").IsVisibleAsync(), "dialog closed");
    Check(await CurrentStatus() == "In Progress", await CurrentStatus());
    await page.ClickAsync("#resolve-dialog button:has-text('Cancel')");
    return "Dialog stayed open; status still In Progress";
});

await Test("TC36", "Resolution", "Resolve with a summary",
    "Status Resolved and the Resolution box shows the summary", async () =>
{
    await page.ClickAsync("button[aria-label='Move ticket to Resolved']");
    await page.FillAsync("#resolution", "Replaced the HDMI cable at the wall plate.");
    await page.ClickAsync("#resolve-dialog button:has-text('Mark resolved')");
    var toast = await LastToast();
    await Expect(page.Locator(".resolution")).ToContainTextAsync("Replaced the HDMI cable");
    return toast;
});

await Test("TC37", "Tickets", "Requester confirms the fix",
    "Ticket becomes Closed and read-only", async () =>
{
    await Login(Ana, anaPassword);
    await page.GotoAsync($"{baseUrl}/Tickets/Details/{newTicketId}");
    await Expect(page.Locator(".resolution")).ToContainTextAsync("Replaced the HDMI cable");
    await page.ClickAsync("button:has-text(\"Yes, it's fixed\")");
    await Expect(page.Locator(".flow-step.is-current .flow-label")).ToHaveTextAsync("Closed");
    await Expect(page.Locator(".readonly-note")).ToContainTextAsync("closed and read-only");
    Check(await page.Locator("#reply-body").CountAsync() == 0, "reply box still shown");
    return "Closed, reply box removed";
});

await Test("MON2", "Monitor", "Navigate closed history with the keyboard",
    "Five steps, latest visit, no status actions", async () =>
{
    var steps = page.Locator(".flow-btn");
    await Expect(steps).ToHaveCountAsync(5);
    await steps.First.FocusAsync();
    await page.Keyboard.PressAsync("End");
    await Expect(steps.Last).ToBeFocusedAsync();
    await page.Keyboard.PressAsync("Home");
    await page.Keyboard.PressAsync("ArrowRight");
    await page.Keyboard.PressAsync("Space");
    await Expect(steps.Nth(1)).ToHaveAttributeAsync("aria-expanded", "true");
    await page.Keyboard.PressAsync("ArrowLeft");
    await page.Keyboard.PressAsync("Enter");
    await Expect(page.Locator("#stage-info strong")).ToHaveTextAsync("Open");
    await page.ClickAsync("#stage-info a");
    await Expect(page.Locator(".tl-event:target")).ToBeFocusedAsync();
    await Expect(page.Locator(".flow-btn[aria-current=step] .flow-label")).ToHaveTextAsync("Closed");
    await Expect(page.Locator(".flow-plain")).ToContainTextAsync("Closed. No further changes.");
    await Expect(page.Locator(".flow-actions, #reply-body")).ToHaveCountAsync(0);
    return "Closed and locked";
});

await Test("MON3", "Monitor", "Return to filtered tickets on a narrow screen",
    "All labels fit and queue filters survive", async () =>
{
    await page.SetViewportSizeAsync(320, 740);
    try
    {
        var queue = $"{baseUrl}/Tickets?status=Closed&sort=newest&page=1";
        await page.GotoAsync(queue);
        await page.Locator(".tc-title").First.ClickAsync();
        await Expect(page.Locator(".flow-label")).ToHaveCountAsync(5);
        Check(await page.EvaluateAsync<bool>(@"Array.from(document.querySelectorAll('.flow-label')).every(el => {
            const r = el.getBoundingClientRect();
            return r.left >= 0 && r.right <= innerWidth && el.scrollWidth <= el.clientWidth;
        })"), "clipped label");
        await page.ClickAsync(".back");
        await Expect(page).ToHaveURLAsync(queue);
        return "320px queue round trip";
    }
    finally { await page.SetViewportSizeAsync(1280, 900); }
});

// ---------------------------------------------------------------------------
// 7. Administrator
// ---------------------------------------------------------------------------

await Test("TC38", "Dashboard", "Admin dashboard",
    "Shows 4 stat cards and the technician workload table", async () =>
{
    await Login(Admin, adminPassword);
    await page.Locator(".stat").First.WaitForAsync();
    await Expect(page.Locator("h2:has-text('Technician workload')")).ToBeVisibleAsync();
    return $"{await page.Locator(".stat").CountAsync()} stat cards and workload table";
});

await Test("TC39", "Assignment", "Assign a ticket to a technician",
    "Assign dialog lists technicians; ticket is assigned to Jose Reyes", async () =>
{
    await page.GotoAsync($"{baseUrl}/Tickets/Details/7"); // seeded unassigned Wi-Fi ticket
    await page.ClickAsync("summary:has-text('Actions')");
    await page.ClickAsync("button.menu-item:has-text('Assign')");
    var options = await page.Locator("#assign-dialog .pick").CountAsync();
    await page.ClickAsync("#assign-dialog .pick:has-text('Jose Reyes')");
    await page.ClickAsync("#assign-dialog button.btn-primary");
    var toast = await LastToast();
    await Expect(page.Locator(".props")).ToContainTextAsync("Jose Reyes");
    return $"{options} technicians offered. {toast}";
});

await Test("TC40", "Users", "Create a technician with IT personnel details",
    "User appears in the list as Technician with specialization Printer", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users/Create");
    await page.FillAsync("#FullName", "Tina Tech");
    await page.FillAsync("#Email", techEmail);
    await page.ClickAsync(".role-option:has-text('Technician')");
    await Expect(page.Locator("[data-show-when-role]")).ToBeVisibleAsync();
    await page.SelectOptionAsync("#SpecializationId", new SelectOptionValue { Label = "Printer" });
    await page.FillAsync("#ContactNumber", "0917 123 4567");
    await page.FillAsync("#Password", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    var toast = await LastToast();
    await page.GotoAsync($"{baseUrl}/Users?q=Tina");
    await Expect(page.Locator("tbody tr")).ToContainTextAsync("Printer");
    return toast;
});

await Test("TC41", "Users", "Technician fields hidden for other roles",
    "Choosing Employee hides the IT personnel details", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users/Create");
    await page.ClickAsync(".role-option:has-text('Employee')");
    await Expect(page.Locator("[data-show-when-role]")).ToBeHiddenAsync();
    return "Hidden for Employee";
});

await Test("TC42", "Users", "Duplicate email and invalid phone",
    "Shows 'An account with this email already exists.' and 'Enter a valid phone number.'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users/Create");
    await page.FillAsync("#FullName", "Copy Cat");
    await page.FillAsync("#Email", techEmail);
    await page.ClickAsync(".role-option:has-text('Technician')");
    await page.FillAsync("#ContactNumber", "call me maybe");
    await page.FillAsync("#Password", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var phone = (await page.Locator("[data-valmsg-for='ContactNumber']").TextContentAsync() ?? "").Trim();
    Check(phone == "Enter a valid phone number.", "phone: " + phone);
    // Fix the phone; the duplicate email is then reported.
    await page.FillAsync("#ContactNumber", "0917 123 4567");
    await page.FillAsync("#Password", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var email = (await page.Locator("[data-valmsg-for='Email']").TextContentAsync() ?? "").Trim();
    Check(email.Contains("already exists"), "email: " + email);
    return $"{phone} / {email}";
});

await Test("TC43", "Users", "Cancel in the confirmation dialog",
    "Choosing Cancel leaves the user active", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users?q={regEmail}");
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Deactivate')").ClickAsync();
    await page.ClickAsync("#confirm-dialog button:has-text('Cancel')");
    await Expect(row).ToContainTextAsync("Active");
    return "User still Active";
});

await Test("TC44", "Users", "Deactivate a user",
    "Badge changes to Deactivated", async () =>
{
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Deactivate')").ClickAsync();
    await ConfirmDialog();
    var toast = await LastToast();
    await page.GotoAsync($"{baseUrl}/Users?q={regEmail}");
    await Expect(page.Locator("tbody tr").First).ToContainTextAsync("Deactivated");
    return toast;
});

await Test("TC45", "Users", "Admin cannot deactivate or delete their own account",
    "Own row has no Deactivate or Delete action", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users?q=admin@abag.local");
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    var deactivate = await row.Locator("button:has-text('Deactivate')").CountAsync();
    var delete = await row.Locator("button:has-text('Delete')").CountAsync();
    Check(deactivate == 0 && delete == 0, $"deactivate={deactivate}, delete={delete}");
    return "Only Edit and Reset password offered";
});

await Test("TC46", "Users", "Reset a password",
    "A temporary password is shown once and the user is flagged 'Must change password'", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users?q={techEmail}");
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Reset password')").ClickAsync();
    await ConfirmDialog();
    tempPassword = (await page.Locator(".big-code").TextContentAsync() ?? "").Trim();
    Check(Regex.IsMatch(tempPassword, "^[A-Z][a-z]{4}[0-9]{5}$"), "Unexpected temporary password format");
    await Expect(page.Locator("tbody")).ToContainTextAsync("Must change password");
    return "Temporary password shown";
});

await Test("TC47", "Users", "Delete a user without history",
    "User is removed from the list", async () =>
{
    await page.GotoAsync($"{baseUrl}/Users/Create");
    await page.FillAsync("#FullName", "Delete Me");
    await page.FillAsync("#Email", deleteEmail);
    await page.ClickAsync(".role-option:has-text('Employee')");
    await page.FillAsync("#Password", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await LastToast();
    await page.GotoAsync($"{baseUrl}/Users?q={deleteEmail}");
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Delete account')").ClickAsync();
    await ConfirmDialog();
    var toast = await LastToast();
    await page.GotoAsync($"{baseUrl}/Users?q={deleteEmail}");
    await Expect(page.Locator(".empty h3")).ToHaveTextAsync("No users found");
    return toast;
});

await Test("TC48", "Categories", "Add a category",
    "Category appears in the list", async () =>
{
    await page.GotoAsync($"{baseUrl}/Categories");
    await page.FillAsync("#Form_Name", categoryName);
    await page.FillAsync("#Form_Description", "Desk phones and mobiles");
    await page.ClickAsync("button:has-text('Add category')");
    var toast = await LastToast();
    await Expect(page.Locator("tbody")).ToContainTextAsync(categoryName);
    return toast;
});

await Test("TC49", "Categories", "Duplicate category name",
    "Shows 'A category with this name already exists.'", async () =>
{
    await page.FillAsync("#Form_Name", categoryName.ToUpperInvariant());
    await page.ClickAsync("button:has-text('Add category')");
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var err = (await page.Locator("[data-valmsg-for='Form.Name']").TextContentAsync() ?? "").Trim();
    Check(err == "A category with this name already exists.", err);
    return err;
});

await Test("TC50", "Categories", "Rename a category",
    "New name is shown in the list", async () =>
{
    await page.GotoAsync($"{baseUrl}/Categories");
    var row = page.Locator($"tbody tr:has-text('{categoryName}')");
    await row.Locator("summary").ClickAsync();
    await row.Locator("a:has-text('Rename')").ClickAsync();
    await page.FillAsync("#Name", categoryName + " v2");
    await page.ClickAsync("button:has-text('Save')");
    var toast = await LastToast();
    await Expect(page.Locator("tbody")).ToContainTextAsync(categoryName + " v2");
    categoryName += " v2";
    return toast;
});

await Test("TC51", "Categories", "Deactivated category disappears from the New ticket form",
    "Category is not offered on New ticket after deactivation", async () =>
{
    await page.GotoAsync($"{baseUrl}/Categories");
    var row = page.Locator($"tbody tr:has-text('{categoryName}')");
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Deactivate')").ClickAsync();
    await ConfirmDialog();
    await LastToast();
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    var options = await page.Locator("#CategoryId option").AllTextContentsAsync();
    Check(!options.Contains(categoryName), "still offered");
    return $"Not offered ({options.Count - 1} active categories)";
});

await Test("TC52", "Categories", "Delete rules",
    "Unused category can be deleted; a used one (Hardware) offers no Delete", async () =>
{
    await page.GotoAsync($"{baseUrl}/Categories");
    var used = page.Locator("tbody tr:has-text('Hardware')").First;
    await used.Locator("summary").ClickAsync();
    var usedDelete = await used.Locator("button:has-text('Delete')").CountAsync();
    await page.Keyboard.PressAsync("Escape");
    var row = page.Locator($"tbody tr:has-text('{categoryName}')");
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Delete')").ClickAsync();
    await ConfirmDialog();
    var toast = await LastToast();
    Check(usedDelete == 0, "Hardware offers Delete");
    await Expect(page.Locator("tbody")).Not.ToContainTextAsync(categoryName);
    return toast;
});

await Test("TC53", "Analytics", "Analytics page and period switch",
    "Shows 5 figures; switching to 7 days updates the page", async () =>
{
    await page.GotoAsync($"{baseUrl}/Analytics");
    var stats = await page.Locator(".stat").CountAsync();
    await page.ClickAsync(".tabs a:has-text('7 days')");
    await page.WaitForURLAsync(new Regex("days=7"));
    await Expect(page.Locator(".tabs a.is-active")).ToHaveTextAsync("7 days");
    Check(stats == 5, $"{stats} figures");
    return "5 figures; 7-day view active";
});

await Test("TC54", "Audit log", "Failed logins are logged",
    "Searching the audit log for LoginFailed finds entries", async () =>
{
    await page.GotoAsync($"{baseUrl}/Audit");
    await page.FillAsync("#aq", "LoginFailed");
    await page.WaitForURLAsync(new Regex("q=LoginFailed"));
    var rows = await page.Locator("tbody tr").CountAsync();
    Check(rows > 0, "no rows");
    return $"{rows} LoginFailed entries";
});

await Test("TC55", "Messages", "Admin reads and deletes a contact message",
    "Message from TC03 is listed and can be deleted", async () =>
{
    await page.GotoAsync($"{baseUrl}/Messages");
    var msg = page.Locator($".msg:has-text('{contactSubject}')");
    await Expect(msg).ToBeVisibleAsync();
    await msg.Locator("button:has-text('Delete')").ClickAsync();
    await ConfirmDialog();
    var toast = await LastToast();
    await Expect(page.Locator($".msg:has-text('{contactSubject}')")).ToHaveCountAsync(0);
    return toast;
});

// ---------------------------------------------------------------------------
// 8. Account rules that need another login
// ---------------------------------------------------------------------------

await Test("TC56", "Login", "Deactivated user cannot log in",
    "Shows 'This account has been deactivated.'", async () =>
{
    await Login(regEmail, testPassword);
    var msg = (await page.Locator(".auth-login-panel .validation-summary-errors").TextContentAsync() ?? "").Trim();
    Check(msg.Contains("deactivated"), msg);
    return msg;
});

await Test("TC57", "Login", "Temporary password forces a password change",
    "After logging in with the temporary password the user can only see Change password", async () =>
{
    await Login(techEmail, tempPassword);
    Check(page.Url.Contains("/Account/ChangePassword"), page.Url);
    await page.GotoAsync($"{baseUrl}/Tickets");
    Check(page.Url.Contains("/Account/ChangePassword"), "could open /Tickets");
    await page.FillAsync("#CurrentPassword", tempPassword);
    await page.FillAsync("#NewPassword", testPassword);
    await page.FillAsync("#ConfirmPassword", testPassword);
    await page.ClickAsync("button:has-text('Change password')");
    var toast = await LastToast();
    return toast;
});

// ---------------------------------------------------------------------------
// 9. Responsive layout
// ---------------------------------------------------------------------------

await Test("TC58", "Responsive", "Mobile layout",
    "On a 375px-wide phone the menu becomes a bottom bar and nothing overflows sideways", async () =>
{
    var phone = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 375, Height = 812 } });
    var p = await phone.NewPageAsync();
    await p.GotoAsync($"{baseUrl}/Account/Login");
    await p.FillAsync("#Email", Ana);
    await p.FillAsync("#Password", anaPassword);
    await p.ClickAsync("button:has-text('Log in')");
    await p.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var box = await p.Locator("nav.rail").BoundingBoxAsync();
    var overflow = await p.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth");
    await phone.CloseAsync();
    Check(box is not null && box.Y > 700, $"menu at y={box?.Y}");
    Check(!overflow, "page scrolls sideways");
    return $"Bottom bar at y={box!.Y:0}, no sideways scrolling";
});

await Test("TC59", "Responsive", "Admin pages fit a phone screen",
    "Users, Categories, Analytics, All tickets and Audit log do not scroll sideways at 375px", async () =>
{
    var phone = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 375, Height = 812 } });
    var p = await phone.NewPageAsync();
    await p.GotoAsync($"{baseUrl}/Account/Login");
    await p.FillAsync("#Email", Admin);
    await p.FillAsync("#Password", adminPassword);
    await p.ClickAsync("button:has-text('Log in')");
    await p.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var bad = new List<string>();
    foreach (var url in new[] { "/", "/Users", "/Categories", "/Analytics", "/Tickets", "/Audit", "/Messages" })
    {
        await p.GotoAsync(baseUrl + url);
        await p.WaitForLoadStateAsync(LoadState.NetworkIdle);
        if (await p.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth")) bad.Add(url);
    }
    await phone.CloseAsync();
    Check(bad.Count == 0, "scrolls sideways: " + string.Join(", ", bad));
    return "All 7 pages fit 375px";
});

await Test("TC60", "Users", "Deleting a technician removes their IT personnel record",
    "IT personnel count on the About page goes back down after the technician is deleted", async () =>
{
    async Task<int> PersonnelCount()
    {
        await page.GotoAsync($"{baseUrl}/Home/About");
        var text = await page.Locator(".about-stats").InnerTextAsync();
        return int.Parse(Regex.Match(text, @"(\d+)\s*IT personnel").Groups[1].Value);
    }
    await Login(Admin, adminPassword);
    var before = await PersonnelCount();
    var email = $"ui.deltech.{stamp}@abag.local";
    await page.GotoAsync($"{baseUrl}/Users/Create");
    await page.FillAsync("#FullName", "Temporary Tech");
    await page.FillAsync("#Email", email);
    await page.ClickAsync(".role-option:has-text('Technician')");
    await page.FillAsync("#Password", testPassword);
    await page.ClickAsync("button:has-text('Create account')");
    await LastToast();
    var during = await PersonnelCount();
    await page.GotoAsync($"{baseUrl}/Users?q={email}");
    var row = page.Locator("tbody tr").First;
    await row.Locator("summary").ClickAsync();
    await row.Locator("button:has-text('Delete account')").ClickAsync();
    await ConfirmDialog();
    await LastToast();
    var after = await PersonnelCount();
    Check(during == before + 1 && after == before, $"before={before}, during={during}, after={after}");
    return $"{before} → {during} → {after}";
});

// ---------------------------------------------------------------------------
// 9. UI update (Nov 2026): role-specific Home pages and light/dark mode
// ---------------------------------------------------------------------------

async Task<string> OverviewText()
{
    await page.Locator(".stat").First.WaitForAsync();
    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    return await page.Locator("main").InnerTextAsync();
}

await Test("TC61", "Dashboard", "Technician Home shows only what a technician needs",
    "No 'Ticket activity' chart or 'Priority of open tickets'; Resolution progress shows Open, Resolved, Closed", async () =>
{
    await Login(Maria, mariaPassword);
    var text = await OverviewText();
    Check(!text.Contains("Ticket activity"), "Ticket activity chart still shown");
    Check(!text.Contains("Priority of open tickets"), "Priority card still shown");
    var names = (await page.Locator(".state-name").AllInnerTextsAsync()).Select(x => x.Trim()).ToList();
    Check(string.Join(",", names) == "Open,Resolved,Closed", "states: " + string.Join(",", names));
    var nums = (await page.Locator(".state-num").AllInnerTextsAsync()).Select(int.Parse).ToList();
    var assigned = int.Parse((await page.Locator(".stat .stat-value").First.InnerTextAsync()).Trim());
    Check(nums[0] == assigned, $"Open box {nums[0]} but 'Assigned to me' {assigned}");
    return $"Open {nums[0]} · Resolved {nums[1]} · Closed {nums[2]}";
});

await Test("TC62", "Dashboard", "Employee Home hides IT-only figures",
    "Cards are Open, Needs your reply, Resolved, Closed; no chart, no priority breakdown, no 'Claim'", async () =>
{
    await Login(Ana, anaPassword);
    var text = await OverviewText();
    var labels = (await page.Locator(".stat .stat-label").AllInnerTextsAsync()).Select(x => x.Trim()).ToList();
    Check(string.Join(",", labels) == "Open,Needs your reply,Resolved,Closed", "cards: " + string.Join(",", labels));
    Check(!text.Contains("Ticket activity") && !text.Contains("Priority of open tickets"), "IT-only card shown");
    Check(!text.ToLowerInvariant().Contains("claim") && !text.Contains("Unassigned"), "IT wording shown to employee");
    var open = int.Parse((await page.Locator(".stat .stat-value").First.InnerTextAsync()).Trim());
    var box = int.Parse((await page.Locator(".state-num").First.InnerTextAsync()).Trim());
    Check(open == box, $"Open card {open} vs Open box {box}");
    return string.Join(", ", labels);
});

await Test("TC63", "Tickets", "Employee sees 'Waiting for IT', never 'Unassigned'",
    "A new ticket nobody has taken shows 'Waiting for IT' in My tickets and on the ticket", async () =>
{
    var title = $"UI waiting check {stamp}";
    await page.GotoAsync($"{baseUrl}/Tickets/Create");
    await page.FillAsync("#Title", title);
    await page.FillAsync("#Description", "Keyboard keys stick on my desk computer.");
    await page.SelectOptionAsync("#CategoryId", new SelectOptionValue { Index = 1 });
    await page.Locator("input[name=Priority][value='Low']").CheckAsync(new() { Force = true });
    await page.ClickAsync("button:has-text('Submit ticket')");
    await page.WaitForURLAsync(new Regex(@"/Tickets/Details/\d+"));
    var side = await page.Locator(".props").InnerTextAsync();
    Check(side.Contains("Waiting for IT to pick it up"), "details: " + side.Replace("\n", " "));
    await page.GotoAsync($"{baseUrl}/Tickets?status=all");
    var list = await page.Locator("#ticket-list").InnerTextAsync();
    Check(!list.Contains("Unassigned"), "'Unassigned' shown to employee");
    var card = page.Locator(".ticket-card", new() { HasText = title });
    await Expect(card.Locator(".waiting-pill")).ToHaveTextAsync("Waiting for IT");
    Check(await page.Locator("#tech").CountAsync() == 0, "technician filter shown to employee");
    return "Waiting for IT shown; no Unassigned, no technician filter";
});

await Test("TC64", "Dashboard", "Administrator Home keeps the full dashboard",
    "Admin still sees Ticket activity, Priority of open tickets and Technician workload", async () =>
{
    await Login(Admin, adminPassword);
    var text = await OverviewText();
    Check(text.Contains("Ticket activity") && text.Contains("Priority of open tickets") && text.Contains("Technician workload"), "admin dashboard incomplete");
    return "All admin sections present";
});

await Test("TC65", "Theme", "Switch to dark mode and back",
    "One button switches to dark, the choice survives a reload, clicking again returns to light", async () =>
{
    await page.GotoAsync($"{baseUrl}/");
    var light = await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");
    await page.ClickAsync("[data-theme-toggle]");
    var theme = await page.EvaluateAsync<string?>("document.documentElement.dataset.theme ?? null");
    var dark = await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");
    var label = await page.GetAttributeAsync("[data-theme-toggle]", "aria-label");
    Check(theme == "dark" && dark != light, $"theme={theme}, bg {light} -> {dark}");
    Check(label == "Switch to light mode", "label: " + label);
    await page.ReloadAsync();
    var after = await page.EvaluateAsync<string?>("document.documentElement.dataset.theme ?? null");
    Check(after == "dark", "dark mode not remembered after reload");
    await page.ClickAsync("[data-theme-toggle]");
    var back = await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");
    Check(back == light, $"back to {back}, expected {light}");
    return $"{light} -> {dark} -> {back}";
});

await Test("TC66", "Theme", "Dark mode on a phone screen",
    "In dark mode every main page fits a 375px screen and text stays readable", async () =>
{
    var phone = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 375, Height = 812 } });
    var p = await phone.NewPageAsync();
    await p.GotoAsync($"{baseUrl}/Account/Login");
    await p.EvaluateAsync("localStorage.setItem('abag-theme','dark')");
    await p.FillAsync("#Email", Maria);
    await p.FillAsync("#Password", mariaPassword);
    await p.ClickAsync("button:has-text('Log in')");
    await p.WaitForLoadStateAsync(LoadState.NetworkIdle);
    var problems = new List<string>();
    foreach (var path in new[] { "/", "/Tickets", "/Tickets/Details/2", "/Notifications", "/Profile" })
    {
        await p.GotoAsync(baseUrl + path);
        await p.WaitForLoadStateAsync(LoadState.NetworkIdle);
        var wide = await p.EvaluateAsync<int>("document.documentElement.scrollWidth");
        var theme = await p.EvaluateAsync<string?>("document.documentElement.dataset.theme ?? null");
        if (wide > 375) problems.Add($"{path} is {wide}px wide");
        if (theme != "dark") problems.Add($"{path} not dark");
    }
    await phone.CloseAsync();
    Check(problems.Count == 0, string.Join("; ", problems));
    return "5 pages fit 375px in dark mode";
});

// ---------------------------------------------------------------------------
// Summary
// ---------------------------------------------------------------------------

var passed = results.Count(r => r.Pass);
Console.WriteLine(new string('=', 60));
Console.WriteLine($"TOTAL: {results.Count}  PASSED: {passed}  FAILED: {results.Count - passed}");
Console.WriteLine(new string('=', 60));

var csv = new StringBuilder("Test ID,Module,Test Case,Expected Result,Actual Result,Status,Date Tested\n");
string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
foreach (var r in results)
    csv.AppendLine(string.Join(",", Q(r.Id), Q(r.Module), Q(r.Title), Q(r.Expected), Q(r.Actual), r.Pass ? "PASS" : "FAIL", Q(DateTime.Now.ToString("yyyy-MM-dd HH:mm"))));
var csvPath = Path.Combine(resultsDir, "ui-test-results.csv");
await File.WriteAllTextAsync(csvPath, csv.ToString());
Console.WriteLine($"Results saved to {csvPath}");

return passed == results.Count ? 0 : 1;
