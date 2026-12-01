using System.Security.Cryptography;
using System.Text.Json;
using EmCoreInventory.Api.Common;
using EmCoreInventory.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace EmCoreInventory.Api.Auth;

internal sealed record EntraProof(string Flow, string Code, string Verifier);
internal sealed record EntraStartRequest(string Challenge, bool Native, string? WitnessChallenge = null);

public static partial class IdentityService
{
    private const string EntraAppCallback = "com.seacoastdevops.emcoreinventory://entra/complete";
    private static readonly TimeSpan EntraFlowLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EntraCodeLifetime = TimeSpan.FromMinutes(2);

    public static void MapEntraEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/entra/start", StartEntra).RequireRateLimiting(EntraSignIn.StartRateLimit);
        app.MapGet("/api/auth/entra/authorize", AuthorizeEntra);
        app.MapPost("/api/auth/entra/complete", CompleteEntraSignIn);
    }

    private static IResult StartEntra(HttpContext http, DatabaseStore store, EntraSignIn settings, EntraStartRequest request)
    {
        RequireEntra(settings);
        if (!ValidHexToken(request.Challenge))
            throw new ApiException(400, "Invalid Microsoft sign-in challenge.");

        using var db = store.OpenIdentity();
        var flowId = NewEntraToken();
        UserContext? actor = null;
        string? operationHash = null;
        if (request.WitnessChallenge is { } challenge)
        {
            actor = Session(http, db);
            RequireCompany(actor);
            operationHash = ReadWitnessChallenge(http, actor, challenge);
        }

        var now = DateTimeOffset.UtcNow;
        var nowMs = now.ToUnixTimeMilliseconds();
        db.EntraFlows.Where(flow => flow.ExpiresAt <= nowMs).ExecuteDelete();
        db.EntraFlows.Add(new EntraFlow
        {
            IdHash = PasswordHash.Hash(flowId),
            Challenge = request.Challenge,
            Native = request.Native,
            ActorSessionHash = actor?.TokenHash,
            ServiceId = actor?.ServiceId,
            OperationHash = operationHash,
            ExpiresAt = (now + EntraFlowLifetime).ToUnixTimeMilliseconds()
        });
        db.SaveChanges();
        return Results.Ok(new
        {
            flow = flowId,
            url = settings.PublicOrigin + "/api/auth/entra/authorize?flow=" + flowId
        });
    }

    private static IResult AuthorizeEntra(HttpContext http, DatabaseStore store, EntraSignIn settings, string flow)
    {
        RequireEntra(settings);
        using var db = store.OpenIdentity();
        var pending = FindEntraFlow(db, flow, lockRow: false);
        if (pending.CodeHash is not null)
            throw new ApiException(409, "This Microsoft sign-in has already finished.");

        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        var properties = new AuthenticationProperties { RedirectUri = "/" };
        properties.SetString(EntraSignIn.FlowKey, flow);
        if (pending.Native) properties.SetString(EntraSignIn.NativeKey, "1");
        if (pending.ActorSessionHash is not null) properties.SetString(EntraSignIn.WitnessKey, "1");
        return Results.Challenge(properties, [EntraSignIn.Scheme]);
    }

    internal static async Task CompleteEntraTicket(TicketReceivedContext context)
    {
        context.HandleResponse();
        var http = context.HttpContext;
        var flowId = context.Properties?.GetString(EntraSignIn.FlowKey);
        var native = context.Properties?.GetString(EntraSignIn.NativeKey) == "1";
        var settings = http.RequestServices.GetRequiredService<EntraSignIn>();
        var subject = settings.Subject(context.Principal);
        if (!ValidHexToken(flowId) || subject is null)
        {
            await EntraResultPage(http, flowId, null, native);
            return;
        }

        var code = NewEntraToken();
        try
        {
            var store = http.RequestServices.GetRequiredService<DatabaseStore>();
            using var db = store.OpenIdentity();
            using var tx = db.Database.BeginTransaction();
            var pending = FindEntraFlow(db, flowId!, lockRow: true);
            if (pending.CodeHash is not null)
                throw new ApiException(409, "This Microsoft sign-in has already finished.");

            pending.Subject = subject;
            pending.CodeHash = PasswordHash.Hash(code);
            pending.ExpiresAt = DateTimeOffset.UtcNow.Add(EntraCodeLifetime).ToUnixTimeMilliseconds();
            db.SaveChanges();
            tx.Commit();
        }
        catch (ApiException)
        {
            await EntraResultPage(http, flowId, null, native);
            return;
        }
        await EntraResultPage(http, flowId, code, native);
    }

    internal static Task HandleEntraFailure(RemoteFailureContext context)
    {
        context.HandleResponse();
        return EntraResultPage(context.HttpContext, context.Properties?.GetString(EntraSignIn.FlowKey),
            null, context.Properties?.GetString(EntraSignIn.NativeKey) == "1");
    }

    private static async Task EntraResultPage(HttpContext http, string? flow, string? code, bool native)
    {
        var hasFlow = ValidHexToken(flow);
        var success = hasFlow && code is not null;
        var title = success ? "Microsoft sign-in complete" : "Microsoft sign-in interrupted";
        var nonce = NewEntraToken();
        var body = (hasFlow, native) switch
        {
            (true, true) => $"""<a href="{EntraAppCallback}?flow={flow}&amp;code={code}">Return to EMCore</a>""",
            (true, false) => $$"""
                <p>Return to your EMCore tab.</p>
                <script nonce="{{nonce}}">
                const key = "emcore-entra:{{flow}}";
                localStorage.setItem(key, "{{code ?? "failed"}}");
                localStorage.removeItem(key);
                window.close();
                </script>
                """,
            _ => "<p>Return to EMCore to cancel or try again.</p>"
        };
        http.Response.StatusCode = success ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        http.Response.Headers["Content-Security-Policy"] =
            $"default-src 'none'; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; frame-ancestors 'none'; base-uri 'none'";
        await http.Response.WriteAsync($$"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{title}} · EMCore Inventory</title>
            <style nonce="{{nonce}}">
            body { margin: 0; padding: 1.5rem; min-height: 85vh; display: grid; place-items: center;
              font: 1rem system-ui, sans-serif; color: #173d43; background: #edf5f5; }
            main { box-sizing: border-box; width: min(100%, 27rem); padding: 1.5rem; background: white;
              border: 1px solid #bfd3d5; border-radius: 1rem; }
            h1 { font-size: 1.4rem; } a { display: inline-flex; align-items: center; min-height: 48px;
              padding-inline: 1rem; border-radius: .6rem; background: #075f66; color: white; font-weight: 700; }
            </style></head>
            <body><main><strong>EMCore Inventory</strong><h1>{{title}}</h1>{{body}}</main></body>
            </html>
            """, http.RequestAborted);
    }

    private static IResult CompleteEntraSignIn(HttpContext http, DatabaseStore store, EntraSignIn settings, EntraProof proof)
    {
        RequireEntra(settings);
        using var db = store.OpenIdentity();
        using var tx = BeginIdentityWrite(db);
        var flow = VerifyEntraProof(db, proof);
        if (flow.ActorSessionHash is not null)
            throw new ApiException(403, "A witness approval cannot sign in to EMCore.");
        var user = ApprovedEntraUser(db, flow, settings);
        var service = LoginService(db, user)
            ?? throw new ApiException(403, "Your EMCore account has no active service.");
        Audit(db, Effective(user, service, db.ServiceMemberships.Find(user.Id, service.Id)),
            "Signed in", new { method = "microsoft" });
        db.EntraFlows.Remove(flow);
        return CommitSession(http, db, tx, user.Id, service.Id);
    }

    internal static UserContext VerifyEntraWitness(InventoryDbContext identityDb, EntraSignIn settings,
        EntraProof proof, UserContext actor, string operationHash)
    {
        var flow = VerifyEntraProof(identityDb, proof);
        if (flow.ActorSessionHash != actor.TokenHash || flow.ServiceId != actor.ServiceId ||
            flow.OperationHash != operationHash)
            throw new ApiException(422, "Microsoft approval was for a different action. Ask the witness to sign again.");

        var user = ApprovedEntraUser(identityDb, flow, settings);
        var service = identityDb.Services.Find(actor.ServiceId);
        var member = identityDb.ServiceMemberships.Find(user.Id, actor.ServiceId);
        if (service is not { Active: 1, Internal: 0 } || member?.Active != 1)
            throw new ApiException(422, "The witness must have an active account in this service.");
        var witness = Effective(user, service, member);
        RequireIndependentWitness(witness, actor);
        identityDb.EntraFlows.Remove(flow);
        return witness;
    }

    internal static string? CreateWitnessChallenge(HttpContext http, UserContext actor, string operationHash) =>
        http.RequestServices.GetRequiredService<EntraSignIn>().Enabled
            ? WitnessProtector(http).Protect(
                JsonSerializer.Serialize(new[] { actor.TokenHash, actor.ServiceId, operationHash }), EntraFlowLifetime)
            : null;

    private static string ReadWitnessChallenge(HttpContext http, UserContext actor, string challenge)
    {
        if (challenge.Length <= 2048)
        {
            try
            {
                var values = JsonSerializer.Deserialize<string[]>(WitnessProtector(http).Unprotect(challenge));
                if (values is { Length: 3 } && values[0] == actor.TokenHash && values[1] == actor.ServiceId)
                    return values[2];
            }
            catch (CryptographicException) { }
        }
        throw new ApiException(422, "This witness request expired. Cancel and start the inventory action again.");
    }

    private static ITimeLimitedDataProtector WitnessProtector(HttpContext http) =>
        http.RequestServices.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("EMCore.EntraWitness.v1").ToTimeLimitedDataProtector();

    private static EntraFlow VerifyEntraProof(InventoryDbContext db, EntraProof proof)
    {
        var flow = FindEntraFlow(db, proof.Flow, lockRow: true);
        if (!ValidHexToken(proof.Code) || !ValidHexToken(proof.Verifier) || flow.CodeHash is null ||
            !MatchesEntraToken(flow.CodeHash, proof.Code) || !MatchesEntraToken(flow.Challenge, proof.Verifier))
            throw new ApiException(422, "Microsoft sign-in could not be confirmed. Try again.");
        return flow;
    }

    private static EntraFlow FindEntraFlow(InventoryDbContext db, string flowId, bool lockRow)
    {
        if (!ValidHexToken(flowId))
            throw new ApiException(400, "Invalid Microsoft sign-in request.");
        var hash = PasswordHash.Hash(flowId);
        var query = db.EntraFlows.Where(flow => flow.IdHash == hash);
        var pending = (lockRow ? query.WithRowLock(PostgresRowLock.Update) : query.AsNoTracking()).SingleOrDefault();
        if (pending is null || pending.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            throw new ApiException(422, "This Microsoft sign-in expired. Try again.");
        return pending;
    }

    private static User ApprovedEntraUser(InventoryDbContext db, EntraFlow flow, EntraSignIn settings)
    {
        if (settings.AccountObjectId(flow.Subject) is null)
            throw new ApiException(403, "Microsoft sign-in is unavailable for this directory.");
        return (from account in db.EntraAccounts
         join user in db.Users on account.UserId equals user.Id
         where account.Subject == flow.Subject
         select user).SingleOrDefault()
            ?? throw new ApiException(403, "This Microsoft account has not been invited to EMCore.");
    }

    private static bool ValidHexToken(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool MatchesEntraToken(string hash, string token) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(PasswordHash.Hash(token)));

    private static string NewEntraToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private static void RequireEntra(EntraSignIn settings)
    {
        if (!settings.Enabled) throw new ApiException(404, "Microsoft sign-in is not configured.");
    }
}
