using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MasterPOS.Api.Printing;

/// <summary>Marks a controller OR a single action as a legitimate
/// agent-token consumer (protocol §4.3). Only PrintAgentController carries
/// it — nothing else in the app may ever accept a <c>typ=agent</c> token.
/// The guard checks the method first, then its controller, so either
/// placement works.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowAgentTokenAttribute : Attribute
{
}

/// <summary>
/// Global guard: an agent JWT is a valid signature over the SAME key as
/// user tokens, so <c>[Authorize]</c> alone would happily accept it on every
/// user endpoint — an agent could then act as its tenant. This filter
/// refuses any request whose principal carries <c>typ=agent</c> unless the
/// action's controller is marked <see cref="AllowAgentTokenAttribute"/>.
///
/// Registered ONCE for all controllers (Program.cs AddMvcOptions), so a
/// future controller is protected by default — no per-endpoint discipline
/// required. Runs before the action; anonymous endpoints without a token
/// are unaffected (the guard only fires when an agent token is PRESENT —
/// e.g. an agent wrongly attaching its token to /api/health gets 403, which
/// is correct: that token has exactly one home).
/// </summary>
public sealed class AgentTokenGuardFilter : IAuthorizationFilter
{
    public const string TypeClaim = "typ";
    public const string AgentValue = "agent";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.User.Claims.Any(
                c => c.Type == TypeClaim && c.Value == AgentValue))
            return;

        var allowed = context.ActionDescriptor is ControllerActionDescriptor cad
            && (cad.MethodInfo.GetCustomAttributes(typeof(AllowAgentTokenAttribute), true).Length > 0
                || cad.ControllerTypeInfo.GetCustomAttributes(typeof(AllowAgentTokenAttribute), true).Length > 0);

        if (!allowed)
            context.Result = new ObjectResult(new { message = "Agent tokens cannot call this endpoint." })
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };
    }
}
