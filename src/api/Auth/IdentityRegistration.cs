using EmCoreInventory.Api.Authorization;
using EmCoreInventory.Api.Common;
using EmCoreInventory.Api.Data;
using EmCoreInventory.Api.Onboarding;

namespace EmCoreInventory.Api.Auth;

public static partial class IdentityService
{
    internal static IResult SignUp(HttpContext http, DatabaseStore store, SignupRequest request)
    {
        var fields = UserFields(request.Username, request.Name);
        var details = CompanyDetails(new CompanySaveRequest { Name = request.ServiceName });
        ValidPassword(request.Password);
        var passwordHash = PasswordHash.Create(request.Password);

        using var db = store.OpenIdentity();
        using var tx = BeginIdentityWrite(db);
        if (!db.Users.Any())
            throw new ApiException(409, "The first EMCore administrator must finish setup before signup opens.");
        if (db.Users.Any(user => user.Username.ToLower() == fields.Username))
            throw new ApiException(409, "That username is taken. Choose a different username or sign in.");

        var company = new Service
        {
            Id = Guid.NewGuid().ToString(),
            Name = details.Text("name"),
            Details = details.ToJsonString(),
            Onboarding = PilotRecord.Start()
        };
        var user = new User
        {
            Id = Guid.NewGuid().ToString(),
            Name = fields.Name,
            Username = fields.Username,
            PasswordHash = passwordHash,
            CreatedAt = Body.Now(),
            LicenseLevel = "Driver"
        };
        db.Services.Add(company);
        db.Users.Add(user);
        var membership = AddCompanyAdminMembership(db, user.Id, company.Id, user.LicenseLevel);
        Audit(db, Effective(user, company, membership), "Account created through signup", new { });
        return CommitSession(http, db, tx, user.Id, company.Id);
    }

    private static ServiceMembership AddCompanyAdminMembership(
        InventoryDbContext db, string userId, string serviceId, string licenseLevel)
    {
        var membership = new ServiceMembership
        {
            UserId = userId,
            ServiceId = serviceId,
            Tags = Body.Encode(AccessService.DefaultTags(licenseLevel, "Company Admin"))
        };
        db.ServiceMemberships.Add(membership);
        return membership;
    }
}
