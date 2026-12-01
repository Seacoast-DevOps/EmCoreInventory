using EmCoreInventory.Api.Auth;
using EmCoreInventory.Api.Authorization;
using EmCoreInventory.Api.Common;
using EmCoreInventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EmCoreInventory.Api.Onboarding;

internal static class OnboardingEndpoints
{
    internal static void MapOnboardingEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/signup", IdentityService.SignUp)
            .RequireRateLimiting(OnboardingConstants.SignupRateLimit);
        app.MapGet("/api/onboarding", (HttpContext http, DatabaseStore store) => Handle(http, store, null, false));
        app.MapPost("/api/onboarding", (HttpContext http, DatabaseStore store, PilotWrite request) => Handle(http, store, request, false));
        app.MapGet("/api/onboarding/crew", (HttpContext http, DatabaseStore store) => Handle(http, store, null, true));
    }

    private static async Task<IResult> Handle(HttpContext http, DatabaseStore store, PilotWrite? write, bool crew)
    {
        using var identity = store.OpenIdentity();
        var companyId = IdentityService.Session(http, identity).ServiceId;
        if (write is not null && write.CompanyId != companyId)
            throw new ApiException(409, "The selected company changed. Reload before saving.");
        if (companyId == "platform") throw new ApiException(403, "Select an active company first.");
        await using var tx = await store.BeginCompanyTransactionAsync(identity, companyId, http.RequestAborted,
            write is null ? CompanyLockMode.Read : CompanyLockMode.Write);
        var user = IdentityService.Session(http, identity);
        if (user.ServiceId != companyId) throw new ApiException(409, "The selected company changed. Reload to continue.");
        if (!crew && !AccessService.CompanyAdmin(user)) throw new ApiException(403, "Company Admin access is required.");

        using var tenant = companyId == DatabaseStore.PrimaryServiceId ? null : store.OpenService(companyId, identity);
        var inventory = tenant ?? identity;
        var access = AccessService.Context(inventory, user);
        AccessService.Authorize(access, "home.view");

        var company = identity.Services.Single(s => s.Id == companyId);
        var record = PilotRecord.Read(company.Onboarding);
        if (crew)
        {
            await tx.CommitAsync();
            return Results.Ok(new { companyId, handoff = record?.Handoff });
        }

        var boxes = inventory.InventoryBoxes.AsNoTracking().Where(b => b.Id != "unassigned")
            .OrderBy(b => b.Location).ThenBy(b => b.Name).ThenBy(b => b.Id).AsEnumerable()
            .Where(b => AccessService.StorageAllowed(access, b))
            .Select(b => new PilotContainer(b.Id, b.Location, b.Name)).ToArray();
        var selected = write?.Step == "storage" ? write.ContainerIds ?? [] : record?.SelectedContainers ?? [];
        var unresolved = selected.Length > 0 && inventory.Discrepancies.Any(d =>
            d.Status == DiscrepancyStatus.Open && selected.Contains(d.BoxId));

        if (write is not null)
        {
            if ((record?.Revision ?? 0) != write.ExpectedRevision)
                throw new ApiException(409, "Another admin updated setup. Reload the saved progress before continuing.");
            if (write.Action == "start" && record is null) record = new PilotRecord();
            else if (record is null) throw new ApiException(400, "Start agency setup first.");
            else record.Update(write, user, boxes, unresolved);
            company.Onboarding = Body.Encode(record);
            await identity.SaveChangesAsync(http.RequestAborted);
        }
        await tx.CommitAsync();
        return Results.Ok(new { companyId, record, boxes, hasOpenDiscrepancies = unresolved });
    }
}
