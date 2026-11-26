using System.ComponentModel.DataAnnotations;
using Abag.Models;
using Abag.Models.ViewModels;

namespace Abag.Tests;

/// <summary>Validation attributes on models (required fields, lengths, formats).</summary>
public class ValidationTests
{
    private static List<string> Errors(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results.SelectMany(r => r.MemberNames).ToList();
    }

    [Fact]
    public void Empty_ticket_form_reports_every_required_field()
    {
        var errors = Errors(new TicketCreateViewModel { Title = "", Description = "" });
        Assert.Contains(nameof(TicketCreateViewModel.Title), errors);
        Assert.Contains(nameof(TicketCreateViewModel.Description), errors);
        Assert.Contains(nameof(TicketCreateViewModel.CategoryId), errors);
        Assert.Contains(nameof(TicketCreateViewModel.Priority), errors);
    }

    [Fact]
    public void Ticket_subject_and_description_have_length_limits()
    {
        var m = new TicketCreateViewModel
        {
            Title = new string('a', 151), Description = new string('b', 4001), CategoryId = 1, Priority = TicketPriority.Low
        };
        var errors = Errors(m);
        Assert.Contains(nameof(TicketCreateViewModel.Title), errors);         // TKT-3
        Assert.Contains(nameof(TicketCreateViewModel.Description), errors);
    }

    [Fact]
    public void Valid_ticket_form_has_no_errors()
    {
        var m = new TicketCreateViewModel { Title = "Printer jam", Description = "Paper stuck", CategoryId = 1, Priority = TicketPriority.Low };
        Assert.Empty(Errors(m));
    }

    [Fact]
    public void Register_requires_matching_passwords_and_valid_email()
    {
        var errors = Errors(new RegisterViewModel { FullName = "A", Email = "not-an-email", Password = "Abcdefg1", ConfirmPassword = "different" });
        Assert.Contains(nameof(RegisterViewModel.Email), errors);
        Assert.Contains(nameof(RegisterViewModel.ConfirmPassword), errors);
    }

    [Fact]
    public void Contact_message_checks_email_and_required_fields()
    {
        var errors = Errors(new ContactMessage { Name = "", Email = "bad", Subject = "", Message = "" });
        Assert.Equal(4, errors.Distinct().Count());
    }

    [Theory]
    [InlineData("(032) 230-2101", true)]
    [InlineData("0917 123 4567", true)]
    [InlineData("+63 917 123 4567", true)]
    [InlineData("call me maybe", false)]
    public void Technician_contact_number_must_look_like_a_phone_number(string number, bool valid)
    {
        var t = new Technician { UserId = "u1", ContactNumber = number };
        Assert.Equal(valid, !Errors(t).Contains(nameof(Technician.ContactNumber)));
    }

    [Fact]
    public void Category_name_is_required_and_limited_to_50()
    {
        Assert.Contains(nameof(CategoryFormViewModel.Name), Errors(new CategoryFormViewModel { Name = "" }));
        Assert.Contains(nameof(CategoryFormViewModel.Name), Errors(new CategoryFormViewModel { Name = new string('x', 51) }));
    }
}
