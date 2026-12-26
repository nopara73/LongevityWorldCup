"""Check the responses downloaded by verify-production.sh without logging their contents."""

from email.parser import BytesHeaderParser
import json
from pathlib import Path
import sys


# JavaScript MIME type essences recognized by browsers, including legacy aliases.
# https://mimesniff.spec.whatwg.org/#javascript-mime-type
JAVASCRIPT_TYPES = {
    "application/ecmascript", "application/javascript", "application/x-ecmascript", "application/x-javascript",
    "text/ecmascript", "text/javascript", "text/javascript1.0", "text/javascript1.1", "text/javascript1.2",
    "text/javascript1.3", "text/javascript1.4", "text/javascript1.5", "text/jscript", "text/livescript",
    "text/x-ecmascript", "text/x-javascript",
}


def read_headers(path):
    # A proxy CONNECT or informational response may precede the final headers.
    raw = path.read_bytes().replace(b"\r\n", b"\n").rstrip(b"\n")
    block = raw.split(b"\n\n")[-1]
    return BytesHeaderParser().parsebytes(block.partition(b"\n")[2])


def header_values(headers, name):
    return [value.strip() for value in headers.get_all(name, [])]


def verify_scripts(published, responses):
    scripts = [responses / script.name for script in published.glob("*.js")]
    if not scripts:
        raise ValueError("No published JavaScript to verify")
    previous = responses / "previous-worker"
    if previous.is_file():
        scripts.append(previous)
    for script in scripts:
        headers = read_headers(script)
        if len(header_values(headers, "Content-Type")) != 1 or headers.get_content_type() not in JAVASCRIPT_TYPES:
            raise ValueError(f"Expected a JavaScript Content-Type for {script.name}")
        if (script.name in ("web-push-worker.js", "previous-worker")
                and header_values(headers, "Service-Worker-Allowed") != ["/"]):
            raise ValueError(f"Expected Service-Worker-Allowed: / for {script.name}")


def tokens(headers, name):
    # HTTP methods are case-sensitive. Header names and directives are not.
    values = {token.strip() for field in headers.get_all(name, []) for token in field.split(",")}
    return values if name == "Access-Control-Allow-Methods" else {value.lower() for value in values}


def unique_fields(pairs):
    fields = dict(pairs)
    if len(fields) != len(pairs):
        raise ValueError("Duplicate JSON field")
    return fields


def invalid_number(_):
    # Python accepts NaN and +/-Infinity by default. Browser JSON parsing fails.
    raise ValueError("Invalid JSON number")


def verify_health(report, revision):
    if not isinstance(report, dict) or report.get("status") != "Healthy":
        raise ValueError("Expected a Healthy report")
    checks = report.get("checks")
    if not isinstance(checks, list) or not all(isinstance(check, dict) and check.get("status") == "Healthy"
                                               for check in checks):
        raise ValueError("Expected all health checks to be Healthy")
    website = [check for check in checks if check.get("name") == "website"]
    if len(website) != 1 or not isinstance(website[0].get("data"), dict):
        raise ValueError("Expected one website check with dependency data")
    data = website[0]["data"]
    if data.get("revision") != revision:
        raise ValueError(f"Running website did not report verified revision {revision}")
    count = data.get("athleteCount")
    if data.get("database") != "reachable" or type(count) is not int or count <= 0:
        raise ValueError("Expected a reachable database and a nonempty athlete snapshot")


def verify_events(events, headers):
    if not tokens(headers, "Cache-Control").intersection({"no-cache", "no-store"}):
        raise ValueError("Expected Cache-Control to prevent stale public Events")
    if not isinstance(events, list):
        raise ValueError("Expected a public Event list")
    # PublicEventApiDocument allows opaque IDs, additional fields and an empty feed.
    seen = set()
    for item in events:
        if (not isinstance(item, dict) or item.get("VisibleOnWebsite") is not True
                or not isinstance(item.get("Id"), str) or not item["Id"].strip()
                or not isinstance(item.get("Text"), str)
                or not isinstance(item.get("OccurredAt"), str) or not item["OccurredAt"].strip()
                or type(item.get("Type")) is not int or type(item.get("Relevance")) not in (int, float)):
            raise ValueError("Invalid or nonpublic Event in the public feed")
        if item["Id"] in seen:
            raise ValueError("Duplicate Event ID in the public feed")
        seen.add(item["Id"])


def verify(method, path, status, headers, body, revision, requested_method=None):
    if path != "/health" and not path.startswith("/api/"):
        if status != "404" or "Location" in headers:
            raise ValueError("Expected a 404 without redirection")
        for name, token in (("X-Robots-Tag", "noindex"), ("Cache-Control", "no-store")):
            if token not in tokens(headers, name):
                raise ValueError(f"Missing {name} directive {token}")
        if method == "GET" and b"<title>404 Not Found - Longevity World Cup</title>" not in body:
            raise ValueError("The proxy replaced the application 404 page")
        return

    expected = "204" if method == "OPTIONS" else "200"
    if status != expected:
        raise ValueError(f"Expected HTTP {expected}")
    if path == "/health":
        if "Access-Control-Allow-Origin" in headers:
            raise ValueError("Unexpected CORS origin on health check")
        if "no-store" not in tokens(headers, "Cache-Control"):
            raise ValueError("Health response is missing Cache-Control: no-store")
    elif header_values(headers, "Access-Control-Allow-Origin") != ["*"]:
        raise ValueError("Expected exactly one wildcard Access-Control-Allow-Origin")

    if method == "OPTIONS":
        if requested_method not in tokens(headers, "Access-Control-Allow-Methods"):
            raise ValueError(f"Preflight did not allow {requested_method}")
        if "content-type" not in tokens(headers, "Access-Control-Allow-Headers"):
            raise ValueError("Preflight did not allow content-type")
        return

    if len(header_values(headers, "Content-Type")) != 1 or headers.get_content_type() != "application/json":
        raise ValueError("Expected an application/json response")
    document = json.loads(body, object_pairs_hook=unique_fields, parse_constant=invalid_number)
    if path == "/health":
        verify_health(document, revision)
    elif path == "/api/data/flags":
        if not isinstance(document, list) or not document or not all(isinstance(item, str) and item.strip() for item in document):
            raise ValueError("Expected a nonempty list of flag names")
    elif path == "/api/events":
        verify_events(document, headers)


if __name__ == "__main__":
    if sys.argv[1] == "--scripts":
        try:
            verify_scripts(Path(sys.argv[2]), Path(sys.argv[3]))
        except (OSError, ValueError) as error:
            sys.exit(f"Production script verification failed: {error}")
        sys.exit(0)

    status, header_file, body_file, revision, method, path, *preflight = sys.argv[1:]
    headers = read_headers(Path(header_file))
    body = Path(body_file).read_bytes() if method == "GET" else None
    try:
        verify(method, path, status, headers, body, revision, *preflight)
    except ValueError as error:
        sys.exit(f"Production probe failed for {method} {path} (HTTP {status}): {error}")
