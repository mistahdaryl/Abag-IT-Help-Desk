using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Abag.Data;
using Abag.Models;
using Microsoft.EntityFrameworkCore;

namespace Abag.Services;

/// <summary>What the triage feature suggests for a new ticket.</summary>
public class TriageSuggestion
{
    /// <summary>"ai" when Claude produced it, "keywords" for the built-in fallback.</summary>
    public string Source { get; set; } = "keywords";
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public TicketPriority? Priority { get; set; }
    public string Reason { get; set; } = "";
    public List<string> Steps { get; set; } = new();
}

/// <summary>
/// AI integration: reads the subject and description an employee typed and suggests a
/// category, a priority and a few safe first troubleshooting steps.
///
/// When an Anthropic API key is configured (Ai:ApiKey, kept in user secrets) the text is
/// sent to Claude. Without a key, or if the call fails, a simple keyword matcher is used
/// instead and the result is clearly labelled as such. The employee always makes the final
/// choice; nothing is applied automatically.
/// </summary>
public class TriageService
{
    private readonly AbagDbContext _db;
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private readonly ILogger<TriageService> _log;

    public TriageService(AbagDbContext db, IHttpClientFactory http, IConfiguration config, ILogger<TriageService> log)
    {
        _db = db;
        _http = http;
        _config = config;
        _log = log;
    }

    public bool AiConfigured => !string.IsNullOrWhiteSpace(_config["Ai:ApiKey"]);

    public async Task<TriageSuggestion> SuggestAsync(string title, string description, CancellationToken ct = default)
    {
        var categories = await _db.Categories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync(ct);

        if (AiConfigured)
        {
            try
            {
                var ai = await AskClaudeAsync(title, description, categories, ct);
                if (ai is not null) return ai;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                // Never block ticket submission because the AI is unavailable.
                _log.LogWarning(ex, "AI triage failed; using keyword suggestion instead.");
            }
        }
        return KeywordTriage.Suggest(title, description, categories);
    }

    private async Task<TriageSuggestion?> AskClaudeAsync(string title, string description, List<Category> categories, CancellationToken ct)
    {
        var categoryList = string.Join(", ", categories.Select(c => $"\"{c.Name}\""));
        var system =
            "You are the triage assistant of an IT help desk. Given a ticket written by an employee, " +
            $"choose exactly one category from this list: {categoryList}. " +
            "Choose a priority: Critical (many people cannot work or a security problem), High (this person cannot do their job), " +
            "Medium (broken but there is a workaround), Low (a request or minor annoyance). " +
            "Give up to 3 short, safe first steps the employee can try themselves (no admin rights, nothing destructive). " +
            "Reply with JSON only, no other text, in this shape: " +
            "{\"category\":\"...\",\"priority\":\"Low|Medium|High|Critical\",\"reason\":\"one sentence\",\"steps\":[\"...\"]}";

        var body = new
        {
            model = _config["Ai:Model"] ?? "claude-haiku-5-5",
            max_tokens = 400,
            system,
            messages = new[] { new { role = "user", content = $"Subject: {title}\n\nDescription: {description}" } }
        };

        var client = _http.CreateClient("anthropic");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-api-key", _config["Ai:ApiKey"]);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            _log.LogWarning("AI triage returned HTTP {Status}.", (int)response.StatusCode);
            return null;
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var text = doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString() ?? "";
        return ParseClaudeReply(text, categories);
    }

    /// <summary>Turns Claude's JSON reply into a suggestion. Unknown categories or priorities are dropped, not guessed.</summary>
    public static TriageSuggestion? ParseClaudeReply(string text, List<Category> categories)
    {
        // The model is asked for JSON only; trim anything around the outermost braces just in case.
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        using var json = JsonDocument.Parse(text[start..(end + 1)]);
        var root = json.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var categoryName = Str("category");
        var category = categories.FirstOrDefault(c => string.Equals(c.Name, categoryName, StringComparison.OrdinalIgnoreCase));
        var priority = Enum.TryParse<TicketPriority>(Str("priority"), ignoreCase: true, out var p) && Enum.IsDefined(p) ? p : (TicketPriority?)null;

        var steps = new List<string>();
        if (root.TryGetProperty("steps", out var s) && s.ValueKind == JsonValueKind.Array)
            steps = s.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!.Trim()).Where(x => x.Length > 0).Take(3).ToList();

        if (category is null && priority is null) return null;

        return new TriageSuggestion
        {
            Source = "ai",
            CategoryId = category?.Id,
            CategoryName = category?.Name,
            Priority = priority,
            Reason = Str("reason") ?? "",
            Steps = steps
        };
    }
}

/// <summary>
/// Fallback used when AI is not configured: matches common words in the ticket text to a
/// category and looks for urgency words to pick a priority. Simple and predictable on purpose.
/// </summary>
public static class KeywordTriage
{
    private static readonly Dictionary<string, string[]> CategoryWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Printer"] = new[] { "printer", "print", "printing", "scanner", "scan", "copier", "toner", "paper jam" },
        ["Network"] = new[] { "wifi", "wi-fi", "internet", "network", "vpn", "connection", "connect", "ethernet", "shared drive", "slow internet" },
        ["Email"] = new[] { "email", "e-mail", "outlook", "mailbox", "inbox", "calendar", "distribution list" },
        ["Account and Access"] = new[] { "password", "login", "log in", "locked", "account", "access", "permission", "sign in", "mfa" },
        ["Software"] = new[] { "install", "software", "excel", "word", "app", "application", "crash", "license", "licence", "update", "program" },
        ["Hardware"] = new[] { "laptop", "computer", "pc", "monitor", "keyboard", "mouse", "battery", "screen", "projector", "hdmi", "charger", "headset" },
    };

    private static readonly Dictionary<string, string[]> CategorySteps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Printer"] = new[] { "Turn the printer off and on again and wait for it to finish starting.", "Check for a paper jam or empty tray on the printer's screen.", "Try printing a test page from another computer." },
        ["Network"] = new[] { "Restart your computer and reconnect to the network.", "Check whether colleagues near you have the same problem.", "If you use VPN, disconnect and sign in again." },
        ["Email"] = new[] { "Close and reopen Outlook.", "Check whether webmail works in your browser.", "Note the exact error message, if any." },
        ["Account and Access"] = new[] { "Check that Caps Lock is off and try again.", "Wait 15 minutes if you were locked out after several attempts.", "Note which system or folder you are trying to open." },
        ["Software"] = new[] { "Close the program and open it again.", "Restart your computer to finish pending updates.", "Note the exact error message and what you clicked." },
        ["Hardware"] = new[] { "Check that every cable is plugged in firmly at both ends.", "Restart the device.", "Try the device on another port or computer if you can." },
    };

    private static readonly string[] CriticalWords = { "everyone", "whole office", "all users", "entire floor", "outage", "virus", "ransomware", "hacked", "security", "data breach" };
    private static readonly string[] HighWords = { "urgent", "asap", "cannot work", "can't work", "cant work", "deadline", "not working", "down", "locked out", "cannot log in", "can't log in", "starts at", "meeting in" };
    private static readonly string[] LowWords = { "request", "would like", "when possible", "no rush", "minor", "suggestion", "install" };

    /// <summary>Whole-word match, so "password" does not count as "word" and "happen" not as "app".</summary>
    public static bool Has(string text, string phrase) =>
        Regex.IsMatch(text, $@"(?<![\w]){Regex.Escape(phrase)}(?![\w])", RegexOptions.IgnoreCase);

    public static TriageSuggestion Suggest(string title, string description, IReadOnlyList<Category> categories)
    {
        var text = $" {title} {description} ".ToLowerInvariant();

        // Category: the active category whose keywords appear most often. Title words count double.
        var titleText = $" {title} ".ToLowerInvariant();
        var best = categories
            .Select(c => new
            {
                Category = c,
                Score = CategoryWords.TryGetValue(c.Name, out var words)
                    ? words.Sum(w => (Has(text, w) ? 1 : 0) + (Has(titleText, w) ? 1 : 0))
                    : 0
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();

        // Priority: strongest urgency signal wins; Medium when nothing stands out.
        TicketPriority priority;
        string why;
        if (CriticalWords.Any(w => Has(text, w))) { priority = TicketPriority.Critical; why = "it mentions many people affected or a security issue"; }
        else if (HighWords.Any(w => Has(text, w))) { priority = TicketPriority.High; why = "it sounds like you can't work or it's time-sensitive"; }
        else if (LowWords.Any(w => Has(text, w))) { priority = TicketPriority.Low; why = "it reads like a request rather than a breakdown"; }
        else { priority = TicketPriority.Medium; why = "nothing suggests it's blocking your work"; }

        return new TriageSuggestion
        {
            Source = "keywords",
            CategoryId = best?.Category.Id,
            CategoryName = best?.Category.Name,
            Priority = priority,
            Reason = best is null
                ? $"No category keywords found. Priority {priority} because {why}."
                : $"Matched words for {best.Category.Name}. Priority {priority} because {why}.",
            Steps = best is not null && CategorySteps.TryGetValue(best.Category.Name, out var steps) ? steps.ToList() : new List<string>()
        };
    }
}
