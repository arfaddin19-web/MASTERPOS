using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Api.Features;

public enum RequiredFeature { Payroll, Dining }

/// <summary>
/// Server-side module-availability gate: reads the caller's Company row and
/// blocks the endpoint when the feature isn't enabled for that business —
/// Payroll behind Company.PayrollEnabled, and Table service (dining tables /
/// KOT dining operations) behind Company.BusinessType == Cafe. This is the
/// backend half of the Settings → Business Profile toggles the design phase
/// specified; the frontend hides the matching nav/routes/tabs, this makes
/// the rule hold even against a hand-built request. Runs as an authorization
/// filter, i.e. after JWT auth, so the caller is already identified.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireFeatureAttribute : Attribute, IAuthorizationFilter
{
    private readonly RequiredFeature _feature;

    public RequireFeatureAttribute(RequiredFeature feature) => _feature = feature;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!Guid.TryParse(context.HttpContext.User.FindFirst("companyId")?.Value, out var companyId))
        {
            context.Result = new ForbidResult();
            return;
        }

        var db = context.HttpContext.RequestServices.GetService<MasterPosDbContext>();
        if (db is null)
        {
            context.Result = new ForbidResult();
            return;
        }

        var company = db.Companies.AsNoTracking().FirstOrDefault(c => c.Id == companyId);
        if (company is null)
        {
            context.Result = new ForbidResult();
            return;
        }

        var enabled = _feature switch
        {
            RequiredFeature.Payroll => company.PayrollEnabled,
            RequiredFeature.Dining => company.BusinessType == BusinessType.Cafe || company.BusinessType == BusinessType.Hotel,
            _ => true,
        };
        if (!enabled)
            context.Result = new ObjectResult(new { message = "This feature is not enabled for your business." })
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };
    }
}