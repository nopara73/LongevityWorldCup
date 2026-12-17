# Longevity World Cup for ChatGPT

This directory contains the source manifest and workflow. Submit the generated ZIP. The website serves the tools, OAuth flow and visual card independently of the ZIP. See [OpenAI’s plugin format](https://developers.openai.com/plugins/build/plugins), [authentication guide](https://developers.openai.com/plugins/build/auth) and [submission checklist](https://developers.openai.com/plugins/deploy/submission).

## Build and test

From `LongevityWorldCup.Website` with the repository’s Node.js version and Python 3 available, run

```sh
npm ci --ignore-scripts
npm run build
npm run test:plugin
dotnet test ../LongevityWorldCup.Tests -c Release --filter FullyQualifiedName~WorldCupPlugin
```

Set `PYTHON` to the Python 3 executable if needed. The parity test also builds `.artifacts/longevity-world-cup.zip` at the repository root. The build reads both website clocks, packages their coefficients and unit table, and copies the existing light and dark icons. It includes exactly the files selected by `Scripts/package-world-cup-plugin.mjs`. No server code or credentials belong in the ZIP. For a package-only build after compiling the frontend, use `npm run package:plugin`.

The browser tests embed the real MCP resource in a local test host. The [walkthrough](../LongevityWorldCup.Website/wwwroot/assets/world-cup-plugin-preview.mp4) shows captured local MCP results, synthetic calculator inputs and the isolated review participant. Repeat the flows in ChatGPT with the deployed build before submitting. Record the deployed experience if the review requires ChatGPT itself on screen.

## Configure the website

Use the normal protected server configuration. Never put keys, login details or domain challenges in the package, repository or diagnostic captures.

| Setting | Purpose |
| --- | --- |
| `WorldCupPlugin__CertificatePath` | Absolute path to a persistent RSA PKCS#12 certificate with a private key usable for signing and encryption. Restrict access to the service account. Development can use ephemeral keys. Outside Development the authorization endpoints and bearer requests fail closed without this setting. |
| `WorldCupPlugin__CertificatePassword` | Private key password supplied from protected configuration. |
| `WorldCupPlugin__Callback` | Exact production redirect URI assigned by OpenAI. The default is `https://chatgpt.com/connector_platform_oauth_redirect`. Verify it against the dashboard before activating. |
| `WorldCupPlugin__ReviewerPassword` | Strong random password for the isolated reviewer. Unset disables new reviewer logins. Use a unique secret and supply it only through the dashboard’s reviewer access form. |
| `WorldCupPlugin__DomainChallenge` | Exact plain text provided for domain verification. The challenge URL returns 404 until configured. Remove the value once it is no longer needed. |

Use existing SMTP configuration for one-time codes. A confirmed Challenge session can also link the account. The public OAuth client is `lwc-chatgpt`, uses S256 PKCE, and requires the resource `https://longevityworldcup.com/mcp`. It accepts only its registered callback. Request `offline_access` to refresh the connection. The four permissions are `participation` for progress, `play` for Challenge participation and human guesses, `preferences` for settings and email preferences, and `profile_request` for text-only review requests.

Keep `world-cup-plugin.db` alongside the website database on persistent storage. It contains account links, OpenIddict records and temporary write receipts. The schema is created on first authorization and needs a migration before future schema changes. Protect this file and the ASP.NET Core Data Protection key ring. On disconnect, revoke the grant through `/oauth/revoke` with the token and client ID. Deleting a link on request also requires revoking its grants. Public posts and previously requested preferences have separate lifecycles.

## Reviewer access

Enter `reviewer@world-cup.invalid` on the LWC connection page. Select **Send code** and enter the configured reviewer password on LWC. No email or second factor is required for this account. The first login creates a sample participant with eligible days in `plugin-review.db`. Its check-ins, settings and replies use the isolated store. Use the sample welcome thread from `get_my_progress` for demo replies. Public queries show real public pages. The reviewer’s newsletter toggle stays local. Guess and profile request confirmations are simulated and cannot submit a vote or send mail.

## Release checks

1. Follow [the deployment guide](../LongevityWorldCup.Documentation/ServerDeployment.md) after merge approval. Confirm the deployed revision and `/health`. Test HTTPS discovery at `/.well-known/oauth-protected-resource/mcp` and `/.well-known/oauth-authorization-server`, then run MCP initialization, tool listing, resource reading and anonymous standings. Confirm the proxy preserves the authorization header and streaming responses.
2. Verify the website, support, terms, privacy and recording links in the manifest. Check the publisher identity and available category in the dashboard. Check the applicable [plugin guidelines](https://developers.openai.com/plugins/plugin-guidelines) for health-related calculations and disclosures. Do not collect reports or identifying information.
3. Complete domain verification at `/.well-known/openai-apps-challenge`. Use a verified developer account and the uploaded package’s mixed authentication settings. The generic Agent Plugins 1.0.0 MCP schema disallows additional server properties. The OpenAI upload format specifically requires `extensions["com.openai"].auth` on the server entry. Keep that extension and verify acceptance in the dashboard.
4. Run the five positive and three negative cases in `plugin.json` on desktop and mobile in ChatGPT. Verify a cancellation produces no change and a repeat confirmation produces a single write. Test disconnect, reconnect, listing refresh and role boundaries. Confirm use of the bundled Python script where supported. With execution disabled test the local card. With both unavailable test the clean calculator URLs. Verify no raw lab inputs are forwarded to MCP.
5. Submit the whole package for review together. A successful scan or approval does not publish the plugin. Publish the approved version only after the launch decision and check discovery from a separate account.
