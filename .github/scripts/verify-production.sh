#!/bin/sh
set -eu

verified_sha="$1"
work="$2"
publish_output="$3"
deploy_source="$4"
previous_worker_version="${5:-}"

health_url="https://www.longevityworldcup.com/health"
headers="$work/probe-headers.txt"
body="$work/probe-body"
verify_response() {
  python3 "$deploy_source/.github/scripts/verify_response.py" \
    "$status" "$headers" "$body" "$verified_sha" "$@"
}

for attempt in $(seq 1 24); do
  if status="$(curl -fsS --max-time 10 "$health_url" -D "$headers" -o "$body" -w '%{http_code}')"; then
    break
  fi

  if [ "$attempt" -eq 24 ]; then
    echo "Production health check failed: $health_url"
    sudo systemctl status longevityworldcup.service --no-pager -l || true
    exit 1
  fi

  sleep 5
done
verify_response GET /health

# These read-only probes may time out before reaching the origin. Discard
# incomplete output (including curl's status code) and retry that transfer once.
probe() {
  url=$1
  shift
  if result="$(curl -sS --max-time 10 "$@" "$url")"; then
    printf '%s' "$result"
  else
    code=$?
    if [ "$code" -ne 28 ]; then
      echo "Production probe failed for $url (curl $code)." >&2
      return "$code"
    fi
    echo "Production probe timed out for $url; retrying once." >&2
    curl -sS --max-time 10 "$@" "$url"
  fi
}

check_probe() {
  method=$1
  path=$2
  host=$3
  shift 3
  status="$(probe "https://$host$path" -D "$headers" -o "$body" -w '%{http_code}' "$@")"
  verify_response "$method" "$path"
}

for missing_path in /missing-public-page-deploy-verification /athlete/missing-athlete-deploy-verification /league/missing-league-deploy-verification /flag/missing-flag-deploy-verification /error/404.html; do
  check_probe GET "$missing_path" longevityworldcup.com
  check_probe HEAD "$missing_path" longevityworldcup.com --head
done

origin="Origin: https://public-api-client.example"
for public_path in /api/data/flags /api/events; do
  check_probe GET "$public_path" www.longevityworldcup.com -f -H "$origin"
done

preflight() {
  status="$(probe "https://www.longevityworldcup.com$1" -f -X OPTIONS \
    -D "$headers" -o /dev/null -w '%{http_code}' \
    -H "$origin" \
    -H "Access-Control-Request-Method: $2" \
    -H "Access-Control-Request-Headers: content-type")"
  verify_response OPTIONS "$1" "$2"
}
preflight /api/data/pheno-age POST
preflight /api/events GET

downloaded_script="$work/deployed-script.js"
script_headers="$work/script-headers"
mkdir "$script_headers"
verify_script() {
  script_key="$1"
  expected_hash="$2"
  response_headers="$3"
  shift 3
  # Retry a temporary transfer failure before judging the deployed bytes.
  if ! script_status="$(curl -fsS --max-time 10 --retry 1 --retry-delay 1 --retry-max-time 12 --write-out '%{http_code}' \
    "https://longevityworldcup.com/js/$script_key" "$@" \
    -D "$response_headers" -o "$downloaded_script")" || [ "$script_status" != 200 ]; then
    echo "Could not download deployed script: $script_key (HTTP $script_status)" >&2
    exit 1
  fi
  actual_hash="$(sha256sum "$downloaded_script")"
  actual_hash="${actual_hash%% *}"
  if [ "$expected_hash" != "$actual_hash" ]; then
    echo "Deployed script content differs from the verified artifact: $script_key" >&2
    exit 1
  fi
}

for script_path in "$publish_output"/wwwroot/js/*.js; do
  script_name="$(basename "$script_path")"
  expected_hash="$(sha256sum "$script_path")"
  expected_hash="${expected_hash%% *}"
  # Match AssetVersionProvider and browser imports. A commit-only query or
  # another host can bypass a stale cached response on the public site.
  version="$(printf '%.16s' "$expected_hash")"
  verify_script "$script_name?v=$version" "$expected_hash" "$script_headers/$script_name"

  # updateViaCache: none revalidates the installed URL. A fresh versioned
  # URL can succeed while the edge still serves old bytes to subscribers.
  if [ "$script_name" = web-push-worker.js ] && [ -n "$previous_worker_version" ] &&
     [ "$previous_worker_version" != "$version" ]; then
    verify_script "$script_name?v=$previous_worker_version" "$expected_hash" "$script_headers/previous-worker" \
      -H "Service-Worker: script" -H "Cache-Control: max-age=0"
  fi
done
rm -f "$downloaded_script"
python3 "$deploy_source/.github/scripts/verify_response.py" --scripts "$publish_output/wwwroot/js" "$script_headers"

# Use the restricted-origin probe to confirm the same release is still healthy
# after every script has been downloaded.
check_probe GET /health www.longevityworldcup.com -f -H "$origin"

checkout_status="$(git status --short)"
if [ -n "$checkout_status" ]; then
  echo "Server checkout was dirtied during deploy."
  printf '%s\n' "$checkout_status"
  exit 1
fi

sudo systemctl status longevityworldcup.service --no-pager
sudo sh "$deploy_source/LongevityWorldCup.Website/Scripts/sync-outage-assets.sh" \
  "$publish_output/wwwroot" /var/www/longevityworldcup-errors /etc/nginx/snippets/lwc-error-page.conf
echo "Verified production revision $verified_sha, health, public API, CORS, 404 responses and scripts."
