using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ProductionControl.Domain.Auth;
using ProductionControl.Persistence.Context;

namespace ProductionControl.WebAPI.Services;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePageAccessAttribute(string pageKey = "", bool adminOnly = false) : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (!int.TryParse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<ProductionControlDbContext>();
        var user = await db.Users.AsNoTracking().Include(x => x.RoleMaster).FirstOrDefaultAsync(x => x.Id == userId);
        if (user is null || user.Status != AppUserStatus.ACTIVE || (user.RoleMaster is not null && !user.RoleMaster.IsActive))
        {
            context.Result = new ForbidResult();
            return;
        }

        var role = user.RoleMaster?.RoleCode ?? user.Role;
        if (string.Equals(role, "ADMIN", StringComparison.OrdinalIgnoreCase)) return;
        if (adminOnly || string.Equals(role, "VIEWER", StringComparison.OrdinalIgnoreCase) || !user.RoleId.HasValue ||
            !await db.RolePageAccesses.AsNoTracking().AnyAsync(x => x.RoleId == user.RoleId && x.PageKey == pageKey && x.CanAccess))
            context.Result = new ForbidResult();
    }
}
