using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MasterPOS.Api.Web;

/// <summary>Marks a controller OR a single action as a legitimate website
/// token consumer. Only the public web controllers carry it — nothing else in
/// the app may ever accept a <c>typ=web</c> token. The guard checks the
/// method first, then its controller, so either placement works.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowWebTokenAttribute : Attribute
{
}

/// <summary>
/// Global guard, the exact mirror of <c>AgentTokenGuardFilter</c>: a website
/// JWT is a valid signature over the SAME key as user and agent tokens, so
/// <c>[Authorize]</c> alone would happily accept it on every staff endpoint —
/// a website visitor could then act as the tenant's service user across the
/// whole API (read the customer list, edit products, close bills).
///
/// This filter refuses any request whose principal carries <c>typ=web</c>
/// unless the action's controller is marked <see cref="AllowWebTokenAttribute"/>.
///
/// Registered ONCE for all controllers alongside the agent guard (Program.cs
/// AddMvcOptions), so a future controller is protected by default rather than
/// relying on per-endpoint discipline. Anonymous requests without a token are
/// unaffected — the guard only fires when a web token is PRESENT, so an agent
/// or staff token reaching a web endpoint is still rejected by that endpoint's
/// own <c>[Authorize(Roles = "Web")]</c>.
/// </summary>
public sealed class WebTokenGuardFilter : IAuthorizationFilter
{
    public const string TypeClaim = "typ";
    public const string WebValue = "web";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.User.Claims.Any(
                c => c.Type == TypeClaim && c.Value == WebValue))
            return;

        var allowed = context.ActionDescriptor is ControllerActionDescriptor cad
            && (cad.MethodInfo.GetCustomAttributes(typeof(AllowWebTokenAttribute), true).Length > 0
                || cad.ControllerTypeInfo.GetCustomAttributes(typeof(AllowWebTokenAttribute), true).Length > 0);

        if (!allowed)
            context.Result = new ObjectResult(new { message = "Website tokens cannot call this endpoint." })
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };
    }
}
