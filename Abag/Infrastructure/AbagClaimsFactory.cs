using System.Security.Claims;
using Abag.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Abag.Infrastructure;

/// <summary>Adds the full name and the "must change password" flag to the sign-in cookie.</summary>
public class AbagClaimsFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public AbagClaimsFactory(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager,
        IOptions<IdentityOptions> options) : base(userManager, roleManager, options) { }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AbagClaims.FullName, user.FullName));
        if (user.MustChangePassword)
            identity.AddClaim(new Claim(AbagClaims.MustChangePassword, "true"));
        return identity;
    }
}
