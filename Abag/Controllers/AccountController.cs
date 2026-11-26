using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Abag.Controllers;

public class AccountController : AbagController
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly AuditService _audit;

    public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AuditService audit)
    {
        _users = users;
        _signIn = signIn;
        _audit = audit;
    }

    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginViewModel m)
    {
        if (!ModelState.IsValid) return View(m);

        var email = m.Email.Trim();
        var user = await _users.FindByEmailAsync(email);

        // USR-6: deactivated users cannot sign in. Only say so when the password is right.
        if (user is not null && !user.IsActive)
        {
            if (await _users.CheckPasswordAsync(user, m.Password))
            {
                await _audit.LogAsync("LoginBlocked", "Deactivated account tried to sign in.", user.Id, user.Email);
                ModelState.AddModelError("", "This account has been deactivated. Please contact your administrator.");
            }
            else
            {
                await _audit.LogAsync("LoginFailed", "Wrong password.", user.Id, email);
                ModelState.AddModelError("", "Incorrect email or password.");
            }
            return View(m);
        }

        var result = await _signIn.PasswordSignInAsync(user?.UserName ?? email, m.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            await _audit.LogAsync("LoginSucceeded", null, user!.Id, user.Email);
            if (!string.IsNullOrEmpty(m.ReturnUrl) && Url.IsLocalUrl(m.ReturnUrl)) return LocalRedirect(m.ReturnUrl);
            return RedirectToAction("Index", "Home");
        }

        if (result.IsLockedOut)
        {
            await _audit.LogAsync("AccountLocked", "Locked for 15 minutes after repeated failed sign-ins.", user?.Id, email);
            ModelState.AddModelError("", "Too many failed attempts. This account is locked for 15 minutes.");
        }
        else
        {
            await _audit.LogAsync("LoginFailed", user is null ? "Unknown email." : "Wrong password.", user?.Id, email);
            ModelState.AddModelError("", "Incorrect email or password.");
        }
        return View(m);
    }

    [AllowAnonymous, HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new RegisterViewModel());
    }

    /// <summary>AUTH-3: self-registration always creates an Employee account.</summary>
    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Register(RegisterViewModel m)
    {
        if (!ModelState.IsValid) return View(m);

        var user = new ApplicationUser
        {
            FullName = m.FullName.Trim(),
            Email = m.Email.Trim(),
            UserName = m.Email.Trim(),
            EmailConfirmed = true
        };
        var result = await _users.CreateAsync(user, m.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors.DistinctBy(Friendly)) ModelState.AddModelError(e.Code.Contains("Password") ? nameof(m.Password) : "", Friendly(e));
            return View(m);
        }
        await _users.AddToRoleAsync(user, Roles.Employee);
        await _audit.LogAsync("AccountRegistered", $"{user.FullName} registered as Employee.", user.Id, user.Email);
        await _signIn.SignInAsync(user, isPersistent: false);
        Toast($"Welcome to Abag, {Ui.FirstName(user.FullName)}! Your account is ready.");
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await _audit.LogAsync("Logout", null);
        await _signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied() => View();

    [HttpGet]
    public IActionResult ChangePassword() =>
        View(new ChangePasswordViewModel { Forced = User.HasClaim(AbagClaims.MustChangePassword, "true") });

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel m)
    {
        m.Forced = User.HasClaim(AbagClaims.MustChangePassword, "true");
        if (!ModelState.IsValid) return View(m);

        var user = await _users.GetUserAsync(User);
        if (user is null) return RedirectToAction(nameof(Login));

        var result = await _users.ChangePasswordAsync(user, m.CurrentPassword, m.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(e.Code == "PasswordMismatch" ? nameof(m.CurrentPassword) : nameof(m.NewPassword), Friendly(e));
            return View(m);
        }

        user.MustChangePassword = false;
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);
        await _audit.LogAsync("PasswordChanged", null, user.Id, user.Email);
        Toast("Your password has been changed.");
        return RedirectToAction("Index", "Home");
    }

    internal static string Friendly(IdentityError e) => e.Code switch
    {
        "PasswordTooShort" => "Use at least 8 characters.",
        "PasswordRequiresUpper" => "Include at least one upper-case letter (A–Z).",
        "PasswordRequiresLower" => "Include at least one lower-case letter (a–z).",
        "PasswordRequiresDigit" => "Include at least one number (0–9).",
        "PasswordMismatch" => "The current password is incorrect.",
        "DuplicateUserName" or "DuplicateEmail" => "An account with this email already exists.",
        "InvalidEmail" => "Enter a valid email address.",
        _ => e.Description
    };
}
