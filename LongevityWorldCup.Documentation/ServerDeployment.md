# Deployment

## SSH

Use `ssh lwc-server` with the administrator key. The deployment workflow uses its own key. Keep password and keyboard-interactive authentication disabled. Before changing SSH access, verify recovery access and keep a working sudo session open. Validate with `sudo sshd -t` before reloading, then check a fresh, independent key login and an automated deployment.

### In a Hurry
Use the **Auto Deploy on Master** GitHub Actions workflow. It builds the frontend on the runner and transfers that exact artifact to the Node-free production host. For an emergency manual deploy, prepare and stage the artifact first, then use the server flow below instead of a hand-rolled one-liner.

### Prepare a Manual Frontend Artifact

Use a clean, isolated checkout on a trusted workstation with the pinned Node and npm versions.

```sh
git fetch origin master
git switch --detach origin/master
verified_sha="$(git rev-parse HEAD)"

cd LongevityWorldCup.Website
npm ci --ignore-scripts --no-audit --no-fund
npm run build
cd ..

artifact_dir=".artifacts/frontend-${verified_sha}"
mkdir -p "$artifact_dir"
tar -czf "$artifact_dir/frontend-assets.tar.gz" -C LongevityWorldCup.Website/wwwroot js
(
  cd "$artifact_dir"
  sha256sum frontend-assets.tar.gz > frontend-assets.tar.gz.sha256
)

ssh lwc-server "rm -rf /tmp/longevityworldcup-frontend-${verified_sha} && mkdir -p /tmp/longevityworldcup-frontend-${verified_sha}"
scp "$artifact_dir/frontend-assets.tar.gz" "$artifact_dir/frontend-assets.tar.gz.sha256" \
  "lwc-server:/tmp/longevityworldcup-frontend-${verified_sha}/"
printf 'Deploy commit: %s\n' "$verified_sha"
```

### Run the Manual Deployment

From the same trusted checkout and shell used to stage the exact-commit artifact, run the production deployment script over SSH.

```sh
ssh lwc-server "sh -s -- '$verified_sha'" \
  < .github/scripts/deploy-production.sh
```

Publish from the temporary source, not from `~/LongevityWorldCup`. The website build regenerates documentation HTML during publish, and publishing from the checkout can dirty tracked files and break the next pull or deploy.

The production host intentionally does not need Node.js. Generated `wwwroot/js` files are ignored rather than committed. The automatic deploy runner builds and verifies them, packages an exact-commit artifact, checks its checksum after transfer, and injects it into the temporary source before publishing with `BuildFrontend=false`.

The artifact includes both compiled TypeScript and syntax-checked classic scripts
extracted from page templates. The .NET page generator also creates the scoped
stylesheets under `wwwroot/css/athlete-dialog` during publish; these are derived
from tracked shared CSS and do not require Node or a separate transfer artifact.

The production host must have an SDK compatible with the repository's `global.json`. When that pin advances, install the matching SDK before deployment. The deploy preflight resolves the SDK from the isolated source tree and prints both the resolution error and installed SDK list when the host is behind.

Automatic and manual deployments use the same script and host lock. While the site serves traffic, the script stages and verifies a complete release beside the live directory. It stops the single application process only to rename directories and hand its current configuration, subscriptions and generated files to the new release. If startup or a public verification fails, the same handoff restores the previous code with the latest runtime data. If restoring the release itself fails, the deploy log identifies the directory retained for recovery.

Preserve `/var/www/.longevityworldcup/public-content-revisions.json` alongside the database. It stores observed public-content change dates independently of deployment and file timestamps. A missing ledger creates an unknown baseline, so old pages initially omit modification dates instead of acquiring the deployment date. Invalid ledger JSON fails explicitly and should be restored from backup, not silently discarded. See [Content freshness and AI summaries](ContentFreshnessAndAiSummaries.md). Discovery documents are controller endpoints; old `llms.txt`, `llms-full.txt`, `ai/index.md`, and `.well-known/agent-card.json` files left by incremental publish do not take precedence.

### Public origin access

In `/etc/nginx/sites-available/default`, the HTTP-level `geo $realip_remote_addr $lwc_origin_allowed` block checks the original connection peer. Default to 0 and allow only the [Cloudflare IPv4 and IPv6 ranges](https://www.cloudflare.com/ips/), `127.0.0.1` and `::1`. Keep the HTTP and HTTPS public server blocks in sync. Both return 403 for a disallowed peer, trust only those Cloudflare ranges with `set_real_ip_from`, and read the visitor address with `real_ip_header CF-Connecting-IP`. Update both trust lists and the geo block together when the published ranges change.

In every public proxy location, replace `X-Forwarded-For` with `$remote_addr` and clear `CF-Connecting-IP` as shown below. Leave the separate loopback onion listeners in `/etc/nginx/sites-available/tor` unchanged. Keep Kestrel on loopback.

Before a change, back up the active configuration outside `sites-enabled`. Run `sudo nginx -t` before reloading and check that nginx remains active. Verify that both public hostnames serve `/health` over HTTPS through Cloudflare and that direct HTTP and HTTPS connections to the public origin return 403. Check both onion listeners on loopback. Restore and retest the backup if a check fails.

### Access log privacy

Keep the `lwc_combined` access log format in the HTTP section of `/etc/nginx/nginx.conf`. It keeps the request path and referring origin. Full request URLs and referrer paths can include sign-in tokens or checkout information. When restoring nginx, use a harmless query and referrer to check that neither the query nor the referring path appears in the new log entry. Keep historical logs private.

### Public HTTPS transport

The public HTTPS server in `/etc/nginx/sites-available/default` uses HTTP/2 so Chrome can download the homepage styles and portraits over one TLS connection. On the deployed nginx 1.24, the public listeners are:

```nginx
listen 443 ssl http2 default_server;
listen [::]:443 ssl http2 default_server;
http2_max_concurrent_streams 8;
```

The limit gives Chrome room to schedule the header styles and champion portrait before secondary resources saturate a slow connection.

After validating the configuration and reloading nginx, run `curl --http2 -sS -o /dev/null -w '%{http_version} %{http_code}\n' https://longevityworldcup.com/` from an HTTP/2-capable client. Expect `2 200`. The same check with `--http1.1` should return `1.1 200`.

### Application submission proxy timeout

`POST /api/application/application` has a dedicated five-minute ASP.NET Core timeout because an accepted submission may contain up to 37 proof images that must be validated and packaged. The browser waits 310 seconds. Nginx must allow slightly more response-header time than both layers without extending every other public route.

In `/etc/nginx/sites-available/default`, add this exact-match location to the HTTPS `longevityworldcup.com` server. Sibling locations do not inherit proxy directives, so the block must remain complete:

```nginx
location = /api/application/application {
    proxy_pass http://127.0.0.1:5000;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection keep-alive;
    proxy_set_header Host $host;
    proxy_cache_bypass $http_upgrade;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header CF-Connecting-IP "";
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_read_timeout 330s;

    add_header Onion-Location http://lwc7tszawiykmkjoq4u2yxramezkwbdys2wxr2fmf6sdr6ug5t36ckqd.onion$request_uri always;
}
```

For the exact-match location in both onion server blocks, use `proxy_set_header Host $server_name;` and `proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;` and omit the two lines for `CF-Connecting-IP` and `Onion-Location`. Keep the longer timeout local to the application submission route.

Before editing, confirm that the enabled symlinks resolve to those two files and create timestamped backups in `sites-available` (never `sites-enabled`, whose wildcard include would load them). After editing:

1. Run `sudo nginx -t`. If it fails, restore both backups and test again; do not reload invalid configuration.
2. Run `sudo systemctl reload nginx`, then `sudo systemctl is-active --quiet nginx`. If either fails, restore both backups, retest, and reload.
3. Inspect `sudo nginx -T`. There must be exactly three `location = /api/application/application` blocks and three `proxy_read_timeout 330s;` directives. The public exact block must include `Onion-Location`; the two onion exact blocks must not.
4. Verify `/health`, then send an empty JSON `POST /api/application/application` through the public host and both onion listeners (use `127.0.0.1` plus the onion `Host` header for local probes, because curl intentionally refuses `.onion` DNS resolution). Each submission probe must return `400`, proving that the exact location reaches ASP.NET Core validation rather than static handling.

Keep the backups until the application submission path has been verified after deployment.

### Onion service and operator tools

In every proxy location on both loopback listeners in `/etc/nginx/sites-available/tor`, keep `proxy_set_header Host $server_name;`. This passes the configured onion identity to the application regardless of the incoming Host header. Leave the public proxy on `$host` with Cloudflare IP geolocation enabled. The application also recognizes Tor exits on public HTTPS through [Cloudflare's T1 country code](https://developers.cloudflare.com/fundamentals/reference/http-headers/#cf-ipcountry).

After a proxy change, check both loopback listeners as above. Expect 200 for the homepage, health checks, `/internal/site-statistics.html` and its aggregate dashboard. The sign-in API, designer, preview, publishing and individual events should return 403. On ordinary public HTTPS the statistics page should offer operator sign-in, and anonymous requests for individual events should still return 401.

### Reverse proxy error responses

ASP.NET Core owns 404 responses, including the rendered error page, `X-Robots-Tag: noindex, nofollow`, and `Cache-Control: no-store`. The public HTTPS server in `/etc/nginx/sites-available/default` must not define `error_page 404 /404.html` or an internal `/404.html` location: that obsolete mapping replaces the application's response with a generic nginx page and drops its headers. Apply the same rule to both onion server blocks.

Keep `/etc/nginx/snippets/lwc-error-page.conf` and its `proxy_intercept_errors on` setting with only the 502, 503, and 504 mappings, so gateway failures still use the static fallback pages. Do not disable all error interception to fix a 404. See nginx's [proxy interception](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_intercept_errors) and [error-page mapping](https://nginx.org/en/docs/http/ngx_http_core_module.html#error_page) documentation.

Before editing, resolve the enabled symlink and create a timestamped backup in `sites-available`, never `sites-enabled`. Run `sudo nginx -t`, reload nginx, and confirm the service remains active. On a validation or reload failure, restore the backup, retest, and reload. Preserve the application submission timeout, CORS ownership, and onion configuration.

Probe a missing document, athlete, league, and flag through public HTTPS with GET and HEAD, without following redirects. Each must return 404 with no `Location` header, `noindex`, and `no-store`; GET must contain the application's `404 Not Found - Longevity World Cup` title. Check `/error/404.html` directly as well. The automatic deployment runs these probes and rolls back the application release if they fail. Repeat representative probes through the local onion listeners using their onion `Host` header, and verify `/health` after the reload.

### Reverse proxy CORS ownership

The application processes `X-Forwarded-Proto` and `X-Forwarded-For` from one trusted loopback proxy before HTTPS, origin checks and request limits. Keep nginx's `Host` and `X-Forwarded-Proto $scheme` directives on every proxy location and set `X-Forwarded-For` as described above for each listener. Host rewriting is not enabled, and headers from non-loopback senders are ignored. This makes same-origin requests and IP-based limits use the public request rather than the internal HTTP hop.

ASP.NET Core owns the route-specific CORS policies. The nginx reverse-proxy location must pass those response headers through unchanged: do not add `Access-Control-Allow-*` or `Access-Control-Expose-Headers` directives at the proxy layer, and do not intercept `OPTIONS` requests. Adding CORS headers in both layers produces duplicate values that browsers reject; applying wildcard headers in nginx also bypasses the application's restricted policy for non-public routes.

The automatic deployment probes production after each release. It requires exactly one wildcard `Access-Control-Allow-Origin` header on public API GET and preflight responses (including `/api/events`), validates the requested preflight method and header, and rejects an arbitrary-origin CORS header on `/health`.

Configure the repository's `SSH_FINGERPRINT` Actions secret with the production host-key fingerprint to enforce host verification for both artifact transfer and remote deployment. The workflow remains compatible with the existing secret set when it is absent, but then host identity is not pinned.

The temporary source is copied with `rsync -a` from tracked Git files instead of `git archive` so unchanged athlete media keeps its original modification time. Startup uses those timestamps to decide whether profile thumbnails are stale; resetting every athlete image timestamp can force hundreds of thumbnail regenerations before Kestrel starts listening.

These production-owned paths move intact at cutover and rollback.

- `config.json`
- `config.json.bak*`
- `AppData/`
- `wwwroot/generated/`

Deletion is scoped to `wwwroot/athletes/`, the generated-only `wwwroot/js/` directory, and the checkout-owned `wwwroot/css/`, `wwwroot/onboarding/`, `wwwroot/research/`, and `wwwroot/helstab-kihivas/` directories. The static-asset sync also removes a retired directory when it is absent from the new publish output. Other assets, uploads, generated data, configuration, and runtime sidecars are preserved.

Social API token refreshes first try to persist updated token state in `config.json`. If the service account can read but not write that file, the app writes the runtime token fields to `/var/www/.longevityworldcup/runtime-config.json` instead. On startup, that sidecar is applied only when it is newer than `config.json`, so a fresh manual edit to `config.json` takes precedence. Delete or update the sidecar when intentionally resetting social tokens.

Mastodon and Nostr runtime settings also belong in the protected production `config.json`;
see [MastodonApiSetup.md](MastodonApiSetup.md) and [NostrApiSetup.md](NostrApiSetup.md).
Instagram's account ID and long-lived token also belong in this protected config;
see [InstagramApiSetup.md](InstagramApiSetup.md). Preserve its token, expiry, and
last refresh attempt alongside the other rotating fields when applying a newer
base config. Retain `InstagramPublishing` and `SocialDeliveries` with the database
and `wwwroot/generated/instagram/` with the generated assets across releases.
Before an unrelated manual config edit, preserve any newer X, Threads, Facebook, and Instagram token
fields from the sidecar so the fresh base file does not discard their latest refresh state.
The Nostr signing key is a permanent account credential: never copy it into checkout files,
deployment artifacts, command arguments, or logs. Obtain an explicit server-only exception
when the owner has reserved secret storage to themselves. The service verifies the derived
public identity before sending; profile discovery exposes only its public key and relays.

## Telegram announcements

The production service reads its `lwc-telegram` systemd credential through `CREDENTIALS_DIRECTORY`. Use `LoadCredentialEncrypted=lwc-telegram` with a host-encrypted credential in `/etc/credstore.encrypted/`. The credential contains JSON with `botToken` and a numeric `channelId`. Keep the owner backup in their designated secret storage and pass the credential to `systemd-creds encrypt` through standard input.

Verify the bot and the target channel with Telegram's `getMe`, `getChat`, and `getChatMember` methods before enabling delivery. The bot needs permission to post to the channel. The app baselines historical Events on activation. Use the `SocialDeliveries` row and its Telegram permalink to verify delivery. Investigate `review` rows in the channel before retrying an unconfirmed post.

## Scheduled Jobs

IndexNow uses a separate hosted worker and an explicit Production opt-in. Its key and delivery ledger live beside the SQLite database in `indexnow-state.json`, outside the release tree. Preserve and back up that file; do not regenerate it during deployment. See [IndexNow.md](IndexNow.md) for enabling, retries, key verification and status inspection.

Quartz 4 uses its in-memory job store. `LongevityWorldCup.Website/Jobs/ScheduledJobs.cs` registers the UTC schedules, one-shot startup triggers, and the minute-interval crowd age announcement publisher; there are no persisted Quartz tables or serialized triggers to migrate. Application data and job delivery ledgers remain in their existing stores. Shutdown waits for running jobs to complete, and jobs receive Quartz's cancellation token explicitly. `ScheduledJobConfigurationTests` verifies the registered next-fire times, startup triggers, and recurring announcement interval without executing production jobs.

Before merging an SDK pin change, verify that production can resolve the new `global.json` version. Install a missing SDK alongside the existing versions from the official .NET release artifacts, verifying the published checksum and preserving existing host/runtime files. A successful CI build does not establish that the Node-free production publish can resolve that SDK.

## Check Website
https://www.longevityworldcup.com/

1. Desktop, wide screen
2. Desktop, smallest width screen
3. Mobile, portrait
4. Mobile, landscape

## Athletes

### Get Into Position

```sh
sudo su
/var/www/.longevityworldcup
```

### List Athlete Keys
```sh
sqlite3 LongevityWorldCup.db "SELECT Key FROM Athletes;"
```

### Show Athlete Record

```sh
sqlite3 LongevityWorldCup.db "SELECT * FROM Athletes WHERE Key = 'athlete_key';"
```

### Delete Athlete Record
```sh
sqlite3 LongevityWorldCup.db "DELETE FROM Athletes WHERE Key = 'athlete_key';"
```

### Age Guesses

Crowd Age guesses are retained per profile-image content identity. `CrowdAgeProfileImageId` is the athlete's current image identity, and each item in `AgeGuesses` has its own `ProfileImageId`. A byte-identical re-upload reuses its history; a byte-different image starts with zero active guesses while older image histories remain stored.

Content-addressed public portrait and thumbnail files that are no longer active are retained locally for seven days to keep recently opened pages stable, then pruned on a subsequent athlete reload. The guess history retains only image hashes. A privacy removal may also require purging upstream caches that already hold an immutable URL.

On the first deployment of image-bound guessing, unversioned legacy guesses are assigned to the profile image that is live during migration. If no profile image exists then, they stay historical and are not attached to a later upload. Do not bulk-rewrite historical `ProfileImageId` values to the current ID, because that would mix guesses made against different pictures.

The new binary can safely recover unversioned guesses written by a rollback only while `CrowdAgeProfileImageId` still matches the live image. If a rollback is necessary after a profile picture changes, restore the database backup from the same release before bringing the image-aware binary forward again; otherwise those ambiguous rollback-era guesses intentionally remain outside the active aggregate.

#### Check Current Image and Total Historical Guesses

```sh
sqlite3 LongevityWorldCup.db "SELECT Key, CrowdAgeProfileImageId, json_array_length(AgeGuesses) AS HistoricalGuessCount FROM Athletes WHERE Key = 'athlete_key';"
```

#### Count Guesses by Profile Image

```sh
sqlite3 LongevityWorldCup.db "SELECT COALESCE(json_extract(guess.value, '$.ProfileImageId'), '<legacy>') AS ProfileImageId, COUNT(*) AS GuessCount FROM Athletes AS athlete, json_each(athlete.AgeGuesses) AS guess WHERE athlete.Key = 'athlete_key' GROUP BY ProfileImageId ORDER BY GuessCount DESC;"
```

#### Reset All Age Guess History

This is a destructive reset across every profile image, not only the current one. Stop the service before changing the database so its in-memory athlete snapshot cannot continue serving stale Crowd Age state, then restart it to recompute public data, placements, and badges.

```sh
sudo systemctl stop longevityworldcup.service
sqlite3 LongevityWorldCup.db "UPDATE Athletes SET AgeGuesses = '[]' WHERE Key = 'athlete_key';"
sudo systemctl start longevityworldcup.service
```

## Events

### All events
```sh
sqlite3 LongevityWorldCup.db "SELECT * FROM Events ORDER BY OccurredAt DESC;"
```

### All Joined events
```sh
sqlite3 LongevityWorldCup.db "SELECT * FROM Events WHERE Type=1 ORDER BY OccurredAt DESC;"
```

### All New Rank events
```sh
sqlite3 LongevityWorldCup.db "SELECT * FROM Events WHERE Type=2 ORDER BY OccurredAt DESC;"
```

### Delete all events related to a specific slug
```sh
printf "Enter slug: " && read -r SLUG && sqlite3 LongevityWorldCup.db "DELETE FROM Events WHERE instr(Text,'slug['||'$SLUG'||']')>0 OR instr(Text,'prev['||'$SLUG'||']')>0;"
```

## Delete Test Athlete
```sh
printf "Enter slug: " && read -r SLUG && sqlite3 LongevityWorldCup.db "BEGIN; DELETE FROM Events WHERE instr(Text,'slug['||'$SLUG'||']')>0 OR instr(Text,'prev['||'$SLUG'||']')>0; DELETE FROM Athletes WHERE Key='$SLUG'; COMMIT;"
```

## Merge DB files
```sh
sudo sqlite3 /var/www/.longevityworldcup/LongevityWorldCup.db ".backup '/var/www/.longevityworldcup/LongevityWorldCup_merged.db'"
```

## Subscriptions

### View
```sh
cat /var/www/LongevityWorldCup/publish/AppData/subscriptions.txt && echo "Total Subscriptions: $(wc -l < /var/www/LongevityWorldCup/publish/AppData/subscriptions.txt)"
```

### Delete/Unsubscribe

```sh
EMAIL2UNSUB="foo@bar.com"
sudo sed -i "/$EMAIL2UNSUB/d" /var/www/LongevityWorldCup/publish/AppData/subscriptions.txt
```

### Backup
```sh
SUBSCRIPTIONS_FILE="/var/www/LongevityWorldCup/publish/AppData/subscriptions.txt"
BACKUP_DIR="/var/www/LongevityWorldCup/backups"
COUNT_LOG="/var/www/LongevityWorldCup/backups/subscription_counts.log"
TIMESTAMP=$(date '+%Y-%m-%d %H:%M:%S')
BACKUP_FILE="$BACKUP_DIR/subscriptions_$(date +%Y%m%d%H%M%S).txt"

# Ensure the backup directory exists
sudo mkdir -p "$BACKUP_DIR"

# Check the size of the backup directory in bytes
BACKUP_SIZE=$(du -sb "$BACKUP_DIR" | awk '{print $1}')
MAX_SIZE=$((10 * 1024 * 1024))  # 10MB in bytes

if [ "$BACKUP_SIZE" -le "$MAX_SIZE" ]; then
    # Proceed to create backup
    sudo cp "$SUBSCRIPTIONS_FILE" "$BACKUP_FILE"
    echo "Backup created at $BACKUP_FILE"
else
    # Do not create backup, write out warning
    echo "Warning: Backup directory exceeds 10MB, backup not created. This might be an attack."
fi

# Get the current number of subscriptions
CURRENT_SUB_COUNT=$(sudo wc -l < "$SUBSCRIPTIONS_FILE")

# Read the previous subscription count from the log
if [ -f "$COUNT_LOG" ] && [ "$(wc -l < "$COUNT_LOG")" -gt 0 ]; then
    PREV_SUB_COUNT=$(tail -n 1 "$COUNT_LOG" | awk '{print $NF}')
else
    PREV_SUB_COUNT=0
fi

# Calculate the difference in subscriptions
DIFF=$((CURRENT_SUB_COUNT - PREV_SUB_COUNT))

# Log the current subscription count with a human-readable timestamp
echo "$TIMESTAMP $CURRENT_SUB_COUNT" | sudo tee -a "$COUNT_LOG"

# Display results
echo "Current number of subscriptions: $CURRENT_SUB_COUNT"
echo "Difference in subscriptions: $DIFF"
```

## Configure

Before first run on Linux ensure you give permission to the data folder.
```
sudo mkdir -p /var/www/.longevityworldcup
sudo chown -R www-data:www-data /var/www/.longevityworldcup
sudo chmod 700 /var/www/.longevityworldcup
```

After first run, config file is created: 
```sh
sudo nano /var/www/LongevityWorldCup/publish/config.json
```

The app may also create `/var/www/.longevityworldcup/runtime-config.json` for rotated X, Threads, Facebook, and Instagram tokens when `publish/config.json` is read-only to `www-data`.

Configure email delivery through Resend with `SmtpServer: "smtp.resend.com"`,
`SmtpPort: 587`, and `SmtpUser: "resend"`. Set the Resend API key as `SmtpPassword`
in the protected config file or as the service's `LWC_SMTP_PASSWORD` environment
variable, which takes precedence. All email senders use STARTTLS and require a
password before connecting. Gmail OAuth credentials are no longer used.

### Integrations
#### Slack

Add webhook entry to config file:
```
SlackWebhookUrl": ""
```

Add separate error webhook entry to config file:
```
SlackErrorWebhookUrl": ""
```

#### BTCPay Server

Add BTCPay entries to `config.json`:
```
"BTCPayBaseUrl": "https://pay.longevityworldcup.com/",
"BTCPayStoreId": "HdMuY1SVeGgWomYAphnMQfnfhigQUcpSCmpbMegrVLNg",
"BTCPayGreenfieldApiKey": ""
```

Notes:
- Keep `BTCPayGreenfieldApiKey` secret, same handling as SMTP secrets.
- Required API key permissions: `btcpay.store.cancreateinvoice`, `btcpay.store.canviewinvoices`.
- Public-host checkout redirects use `https://longevityworldcup.com/review`, including behind the HTTP reverse proxy. Local/onion origins and result/profile review parameters are preserved. Existing invoices using `/onboarding/application-review.html` remain supported by a permanent redirect.

### Application payment reconciliation

The `ApplicationPaymentWorker` polls a durable `ApplicationPayments` outbox in the existing `/var/www/.longevityworldcup/LongevityWorldCup.db`. It defaults on in Production, independently of Quartz; `EnableApplicationPaymentReconciliation=false` disables it. Development and the integration-test host default off. No BTCPay webhook or additional API permission is required. See [Application payment reconciliation](ApplicationPaymentReconciliation.md) for delivery states, read-only checks, and handling uncertain SMTP delivery.

