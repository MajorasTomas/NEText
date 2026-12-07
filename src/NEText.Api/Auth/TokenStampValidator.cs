using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using NEText.Api.Data;

namespace NEText.Api.Auth;

public static class TokenStampValidator
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var userId = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var stamp = context.Principal?.FindFirst(JwtOptions.SecurityStampClaim)?.Value;

        if (!Guid.TryParse(userId, out var id) || !Guid.TryParse(stamp, out var tokenStamp))
        {
            context.Fail("Token is missing required claims.");
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var isCurrent = await db.Users.AnyAsync(u => u.Id == id && u.DeletedAtUtc == null && u.SecurityStamp == tokenStamp);

        if (!isCurrent)
        {
            context.Fail("Token is no longer valid.");
        }
    }
}
