using Abag.Models;
using Abag.Services;

namespace Abag.Tests;

/// <summary>AI triage: keyword fallback and parsing of Claude's reply.</summary>
public class TriageTests
{
    private static readonly List<Category> Categories = new[]
    {
        "Hardware", "Software", "Network", "Account and Access", "Printer", "Email"
    }.Select((n, i) => new Category { Id = i + 1, Name = n }).ToList();

    [Theory]
    [InlineData("Printer on 2nd floor not working", "Paper jam light is on", "Printer")]
    [InlineData("Cannot connect to VPN", "VPN says authentication failed at home", "Network")]
    [InlineData("Outlook keeps asking for my password", "The Outlook mailbox prompt comes back", "Email")]
    [InlineData("Projector shows no signal", "HDMI from my laptop shows nothing", "Hardware")]
    public void Keyword_triage_picks_the_obvious_category(string title, string description, string expected)
    {
        var s = KeywordTriage.Suggest(title, description, Categories);
        Assert.Equal(expected, s.CategoryName);
        Assert.Equal("keywords", s.Source);
        Assert.NotEmpty(s.Steps);
    }

    [Fact]
    public void Whole_words_only_so_password_does_not_mean_word()
    {
        Assert.False(KeywordTriage.Has(" forgot my password ", "word"));
        Assert.True(KeywordTriage.Has(" microsoft word crashes ", "word"));
    }

    [Theory]
    [InlineData("Internet down for everyone", "The whole office has no connection", TicketPriority.Critical)]
    [InlineData("Laptop not working", "I cannot work, deadline today", TicketPriority.High)]
    [InlineData("Request: install Zoom", "When possible please", TicketPriority.Low)]
    [InlineData("Mouse double clicks", "It sometimes double clicks", TicketPriority.Medium)]
    public void Keyword_triage_reads_urgency(string title, string description, TicketPriority expected) =>
        Assert.Equal(expected, KeywordTriage.Suggest(title, description, Categories).Priority);

    [Fact]
    public void No_match_suggests_no_category()
    {
        var s = KeywordTriage.Suggest("Hello", "Something odd happened", Categories);
        Assert.Null(s.CategoryId);
        Assert.Empty(s.Steps);
    }

    [Fact]
    public void Claude_reply_is_parsed_into_a_suggestion()
    {
        var reply = "{\"category\":\"network\",\"priority\":\"High\",\"reason\":\"VPN problem blocks work\",\"steps\":[\"Restart\",\"Reconnect\",\"Check others\",\"Extra\"]}";
        var s = TriageService.ParseClaudeReply(reply, Categories)!;
        Assert.Equal("ai", s.Source);
        Assert.Equal("Network", s.CategoryName);
        Assert.Equal(TicketPriority.High, s.Priority);
        Assert.Equal(3, s.Steps.Count);   // capped at 3
    }

    [Fact]
    public void Claude_reply_with_unknown_values_is_not_trusted()
    {
        Assert.Null(TriageService.ParseClaudeReply("{\"category\":\"Coffee machine\",\"priority\":\"Extreme\"}", Categories));
        Assert.Null(TriageService.ParseClaudeReply("Sorry, I can't help with that.", Categories));
    }

    [Fact]
    public void Claude_reply_wrapped_in_text_still_parses()
    {
        var s = TriageService.ParseClaudeReply("Here you go:\n{\"category\":\"Printer\",\"priority\":\"low\"}\nThanks", Categories);
        Assert.NotNull(s);
        Assert.Equal(TicketPriority.Low, s!.Priority);
    }
}
