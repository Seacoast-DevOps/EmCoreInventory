# EMCore identity and hosting

## Microsoft sign-in for an agency pilot

Register a **single-tenant** Microsoft Entra application in the pilot agency’s workforce directory. Add a **Web** redirect URI using the EMCore HTTPS hostname and the path `/api/auth/entra/callback`. The ASP.NET Core server handles the Microsoft callback for all clients. Keep the client secret in server configuration.

| Setting | Value |
| --- | --- |
| `Entra__TenantId` | The agency’s Entra directory ID |
| `Entra__ClientId` | The application registration ID |
| `Entra__ClientSecret` | The registration’s client secret |
| `Entra__PublicOrigin` | The HTTPS origin serving both EMCore and `/api`, such as `https://inventory.example.org` |
| `Identity__AllowInitialSetup` | `false` for the public deployment |

For a new database, create the first Seacoast Admin on a private instance before exposing ingress. Initial setup is disabled by default when Entra is enabled and in the supplied container. Set `Identity__AllowInitialSetup=true` only during private initialization.

Under **Home → Users**, create an account or edit an existing one. Set **Microsoft Entra object ID** using the user's object ID in the configured agency directory. Assign the user's EMCore roles and clinical license, then share the app address with them. For a Microsoft-only account, leave the initial password blank. Keep a local password for the platform administrator responsible for company deletion, which requires password confirmation.

Staff choose **Sign in with Microsoft**. On iOS and Android, they complete Microsoft sign-in in the browser and tap **Return to EMCore**. For an inventory action that needs a witness, the second user reviews the action in the prompt and chooses **Witness with Microsoft**. Their sign-in authorizes that specific action under the operator’s current EMCore session.

After installing the web workspace dependencies, sync the native projects with the deployed origin as `VITE_EMCORE_API_ORIGIN`. The web client uses same-origin API requests. The mobile sign-in callback uses the existing app bundle identifier, `com.seacoastdevops.emcoreinventory`, as its URL scheme.

## Azure Container Apps

The repository-root Dockerfile has two image targets. The default `api` target contains the ASP.NET Core Web API on port 8080. The `web` target contains the Vite site and a Caddy proxy on port 8081. Deploy both containers in the same Container App so Caddy can forward `/api` requests to the API over loopback.

Configure external ingress for port 8081 with HTTPS at the ingress. Use that public hostname for Entra’s redirect URI, `Entra__PublicOrigin`, and the native build’s API origin.

- Set `ConnectionStrings__emcore` to the Azure Database for PostgreSQL connection string using a Container Apps secret. EMCore's database role needs permissions to create its schemas, run schema upgrades, and manage records in its database.
- Store `Entra__ClientSecret` as a Container Apps secret. Mount a private persistent directory for ASP.NET Core Data Protection keys and set `DataProtection__KeyPath` to the mount path. Replicas and revisions serving the same hostname need the same key ring and read/write access to that directory.
- Use `GET /api/health` on port 8080 for the API readiness probe and on port 8081 to check the public routing. If Cloudflare proxies the domain, keep `/api/*` outside edge caching and use encrypted origin connections.

## Maine EMS interfaces

Confirm the approved eLicensing roster and license-status interface and the MEFIRS incident identifier with Maine EMS before automating imports. The pilot uses agency-approved Entra accounts and EMCore’s existing incident-number field.

