using Microsoft.AspNetCore.Mvc;

namespace Abag.Infrastructure;

public abstract class AbagController : Controller
{
    protected Actor Me => Actor.From(User);

    protected bool IsAjax => Request.Headers["X-Requested-With"] == "XMLHttpRequest";

    protected void Toast(string message, string type = "success")
    {
        TempData["Toast"] = message;
        TempData["ToastType"] = type;
    }

    /// <summary>JSON for AJAX forms: { ok, message, redirect? }. Without JavaScript, redirects back with a message.</summary>
    protected IActionResult Result(OpResult r, string? redirect = null)
    {
        if (!IsAjax)
        {
            Toast(r.Message, r.Ok ? "success" : "error");
            return LocalRedirect(redirect ?? BackUrl());
        }
        if (r.Ok && redirect is not null) Toast(r.Message);
        Response.StatusCode = r.Ok ? 200 : r.StatusCode;
        return Json(new { ok = r.Ok, message = r.Message, redirect });
    }

    /// <summary>
    /// The page the user came from, but only if it is on this site. A Referer pointing elsewhere
    /// is ignored so the app can never be used to bounce users to another website (open redirect).
    /// </summary>
    private string BackUrl()
    {
        if (Uri.TryCreate(Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
            && string.Equals(referer.Host, Request.Host.Host, StringComparison.OrdinalIgnoreCase))
        {
            var local = referer.PathAndQuery;
            if (Url.IsLocalUrl(local)) return local;
        }
        return "/";
    }

    protected string FirstError() =>
        ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m))
        ?? "Please check the form and try again.";
}
