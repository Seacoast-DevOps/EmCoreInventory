using System.Security.Claims;
using System.Threading.RateLimiting;
using EmCoreInventory.Api.Common;
using EmCoreInventory.Api.Onboarding;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace EmCoreInventory.Api.Auth;

internal sealed record EntraSignIn(string TenantId, string ClientId, string PublicOrigin)
{
    internal const string Scheme = "Entra";
    internal const string FlowKey = "emcore-entra-flow";
    internal const string WitnessKey = "emcore-entra-witness";
    internal const string NativeKey = "emcore-entra-native";
    internal const string CallbackPath = "/api/auth/entra/callback";
    internal const string StartRateLimit = "entra-start";
    internal bool Enabled => TenantId.Length > 0;

    internal static void Register(IServiceCollection services, IConfiguration configuration)
    {
        var auth = services.AddAuthentication();
        var section = configuration.GetSection("Entra");
        var tenant = section["TenantId"];
        var client = section["ClientId"];
        var secret = section["ClientSecret"];
        var origin = section["PublicOrigin"];
        if (new[] { tenant, client, secret, origin }.All(string.IsNullOrWhiteSpace))
        {
            services.AddSingleton(new EntraSignIn("", "", ""));
        }
        else
        {
            if (!Guid.TryParse(tenant, out var tenantId) || !Guid.TryParse(client, out var clientId) ||
                string.IsNullOrWhiteSpace(secret) || !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0 ||
                uri.PathAndQuery != "/" || uri.Fragment.Length != 0)
                throw new InvalidOperationException("Configure Entra:TenantId, ClientId, ClientSecret, and an HTTPS PublicOrigin.");

            var settings = new EntraSignIn(tenantId.ToString(), clientId.ToString(), uri.GetLeftPart(UriPartial.Authority));
            services.AddSingleton(settings);
            // The OIDC handler requires a sign-in scheme. The ticket event exchanges the result
            // for an EMCore handoff instead of issuing a second authentication cookie.
            const string ticketScheme = "EntraTicket";
            auth.AddCookie(ticketScheme).AddOpenIdConnect(Scheme, options =>
            {
                options.Authority = $"https://login.microsoftonline.com/{settings.TenantId}/v2.0";
                options.ClientId = settings.ClientId;
                options.ClientSecret = secret;
                options.SignInScheme = ticketScheme;
                options.CallbackPath = CallbackPath;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.MapInboundClaims = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = settings.PublicOrigin + CallbackPath;
                    context.ProtocolMessage.Prompt = context.Properties.GetString(WitnessKey) == "1"
                        ? "login" : "select_account";
                    return Task.CompletedTask;
                };
                options.Events.OnTicketReceived = IdentityService.CompleteEntraTicket;
                options.Events.OnRemoteFailure = IdentityService.HandleEntraFailure;
            });
        }

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, cancellationToken) => new ValueTask(
                context.HttpContext.Response.WriteAsJsonAsync(
                    new { error = "Too many requests. Try again shortly." }, cancellationToken));
            options.AddPolicy(StartRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1)
                }));
            options.AddPolicy(OnboardingConstants.SignupRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1)
                }));
        });
    }

    internal string? Subject(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirst("tid")?.Value, out var tenant) && tenant.ToString() == TenantId &&
        Guid.TryParse(principal?.FindFirst("oid")?.Value, out var user)
            ? $"{TenantId}:{user:D}" : null;

    internal string? AccountSubject(string objectId)
    {
        if (string.IsNullOrWhiteSpace(objectId)) return null;
        if (!Enabled || !Guid.TryParse(objectId, out var user) || user == Guid.Empty)
            throw new ApiException(400, "Enter the user's Microsoft Entra object ID from the configured tenant.");
        return $"{TenantId}:{user:D}";
    }

    internal string? AccountObjectId(string? subject) =>
        Enabled && subject is not null && subject.StartsWith(TenantId + ":", StringComparison.Ordinal)
            ? subject[(TenantId.Length + 1)..] : null;
}
