from email.message import Message
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

from verify_response import verify, verify_scripts


SHA = "a" * 40
DATA = dict(revision=SHA, database="reachable", athleteCount=1)
WEBSITE = dict(name="website", status="Healthy", data=DATA)
HEALTHY = dict(status="Healthy", checks=[WEBSITE])


def headers(**fields):
    result = Message()
    for key, value in fields.items():
        result[key.replace("_", "-")] = value
    return result


class HealthResponseTests(unittest.TestCase):
    def check(self, report=HEALTHY, status="200", **overrides):
        fields = dict(Content_Type="application/json; charset=utf-8", Cache_Control="no-cache, NO-STORE")
        fields.update(overrides)
        body = report if isinstance(report, bytes) else json.dumps(report, indent=2).encode()
        verify("GET", "/health", status, headers(**fields), body, SHA)

    def test_accepts_formatted_health_and_other_healthy_dependencies(self):
        self.check(dict(HEALTHY, checks=[dict(name="other", status="Healthy"), WEBSITE]))

    def test_a_healthy_substring_is_not_a_healthy_report(self):
        for report in [
            b'{"status":"Healthy",', b'{"status":"Unhealthy","status":"Healthy","checks":[]}',
            b'<html>"status":"Healthy"</html>', [HEALTHY],
            dict(HEALTHY, status="Degraded"), dict(HEALTHY, checks=[]),
            dict(HEALTHY, checks=[dict(WEBSITE, name="another")]),
            dict(HEALTHY, checks=[dict(WEBSITE, status="Unhealthy")]),
            dict(HEALTHY, checks=[WEBSITE, dict(name="other", status="Degraded")]),
            dict(HEALTHY, checks=[WEBSITE, WEBSITE]),
        ]:
            with self.subTest(report=report), self.assertRaises(ValueError):
                self.check(report)

    def test_requires_the_running_commit_and_real_dependency_evidence(self):
        for data in [None, {}, dict(DATA, revision="b" * 40), dict(DATA, revision=None),
                     dict(DATA, database="unreachable"), dict(DATA, athleteCount=0),
                     dict(DATA, athleteCount=True), dict(DATA, athleteCount="1")]:
            with self.subTest(data=data), self.assertRaises(ValueError):
                self.check(dict(HEALTHY, checks=[dict(WEBSITE, data=data)]))

    def test_rejects_redirect_cacheable_health_html_and_arbitrary_cors(self):
        for options in [dict(status="302"), dict(status="204"), dict(Cache_Control="x-no-store"),
                        dict(Content_Type="text/html"), dict(Access_Control_Allow_Origin="*")]:
            with self.subTest(options=options), self.assertRaises(ValueError):
                self.check(**options)

    @unittest.skipUnless(os.name == "posix", "Production uses POSIX sh")
    def test_release_script_stops_on_stale_or_redirected_health(self):
        root = Path(__file__).resolve().parents[2]
        script = root / ".github/scripts/verify-production.sh"
        with tempfile.TemporaryDirectory() as directory:
            # No network client, deployment tools or system services on this PATH.
            work = Path(directory)
            for tool in ("seq", "python3"):
                (work / tool).symlink_to(shutil.which(tool))
            curl = work / "curl"
            curl.write_text(r"""#!/bin/sh
set -eu
while [ "$#" -gt 0 ]; do
  case "$1" in
    -D) printf 'HTTP/2 103\r\n\r\nHTTP/2 %s\r\nContent-Type: application/json\r\nCache-Control: no-store\r\n\r\n' "$CODE" > "$2" ;;
    -o) printf '%s' "$REPORT" > "$2" ;;
  esac
  shift
done
printf '%s' "$CODE"
""")
            curl.chmod(0o700)
            for code, target, reason in [("302", SHA, "Expected HTTP 200"), ("200", "b" * 40, "revision")]:
                with self.subTest(code=code):
                    result = subprocess.run(["/bin/sh", script, target, work, work, root],
                                            env=dict(PATH=directory, CODE=code, REPORT=json.dumps(HEALTHY)),
                                            timeout=10, capture_output=True, text=True)
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(f"GET /health (HTTP {code})", result.stderr)
                    self.assertIn(reason, result.stderr)
                    self.assertNotIn("athleteCount", result.stderr)


class ScriptResponseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.published = Path(temporary.name) / "js"
        self.responses = Path(temporary.name) / "headers"
        self.published.mkdir()
        self.responses.mkdir()
        (self.published / "leagueIcons.js").touch()
        (self.published / "web-push-worker.js").touch()
        self.module = self.responses / "leagueIcons.js"
        self.worker = self.responses / "web-push-worker.js"
        self.module.write_bytes(b"HTTP/2 200\r\ncontent-type: Application/JavaScript; charset=utf-8\r\n\r\n")
        self.worker.write_bytes(b"HTTP/2 200\r\nContent-Type: text/javascript\r\nService-Worker-Allowed: /\r\n\r\n")

    def test_final_script_headers_must_allow_module_execution(self):
        verify_scripts(self.published, self.responses)
        initial = self.module.read_bytes()
        for invalid in [b"", b"Content-Type: text/plain", b"Content-Type: application/octet-stream",
                        b"Content-Type: text/javascript-invalid", b"Content-Type: text/javascript\r\nContent-Type: text/html"]:
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, "leagueIcons.js"):
                self.module.write_bytes(initial + b"HTTP/2 200\r\n" + invalid + b"\r\n\r\n")
                verify_scripts(self.published, self.responses)

    def test_matching_worker_bytes_still_need_site_wide_registration_scope(self):
        for invalid in ("", "Service-Worker-Allowed: /js/", "Service-Worker-Allowed: /\r\nService-Worker-Allowed: /"):
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, "Service-Worker-Allowed"):
                self.worker.write_bytes(f"HTTP/2 200\r\nContent-Type: text/javascript\r\n{invalid}\r\n\r\n".encode())
                verify_scripts(self.published, self.responses)

    def test_worker_update_needs_executable_headers_at_the_previous_url(self):
        previous = self.responses / "previous-worker"
        previous.write_bytes(b"HTTP/2 200\r\nContent-Type: text/javascript\r\n"
                             b"Service-Worker-Allowed: /\r\nCache-Control: max-age=14400\r\n\r\n")
        verify_scripts(self.published, self.responses)
        for invalid, reason in [(b"Content-Type: text/html", "Content-Type"),
                                (b"Content-Type: text/javascript", "Service-Worker-Allowed")]:
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, reason):
                previous.write_bytes(b"HTTP/2 200\r\n" + invalid + b"\r\n\r\n")
                verify_scripts(self.published, self.responses)

    def run_script_probe(self, previous="", stale_url=""):
        if os.name != "posix" or not shutil.which("sha256sum"):
            self.skipTest("Production uses sh and sha256sum")
        script = Path(__file__).with_name("verify-production.sh")
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            # Isolate the shell's download and checksum. No network, service or header checks here.
            for tool in ("seq", "mkdir", "basename", "sha256sum", "rm"):
                (root / tool).symlink_to(shutil.which(tool))
            for tool in ("git", "sudo", "python3"):
                (root / tool).symlink_to(shutil.which("true"))
            assets = root / "wwwroot/js"
            assets.mkdir(parents=True)
            for name in ("icons.js", "web-push-worker.js"):
                (assets / name).write_bytes(b"current")
            curl = root / "curl"
            curl.write_text(r"""#!/bin/sh
set -eu
body=current
while [ "$#" -gt 0 ]; do
  case "$1" in
    https://*/js/*|"Service-Worker: script"|"Cache-Control: max-age=0") printf '%s\n' "$1" >> "$REQUESTS" ;;
  esac
  if [ "$1" = "$STALE_URL" ]; then body=stale; fi
  if [ "$1" = "-o" ]; then output=$2; fi
  shift
done
printf '%s' "$body" > "$output"
printf '200'
""")
            curl.chmod(0o700)
            requests = root / "requests"
            result = subprocess.run(["/bin/sh", script, SHA, root, root, root, previous], timeout=10,
                                    env=dict(PATH=directory, STALE_URL=stale_url, REQUESTS=str(requests)),
                                    capture_output=True, text=True)
            return result, requests.read_text().splitlines()

    def test_script_checksum_uses_the_same_cache_key_as_the_rendered_page(self):
        version = hashlib.sha256(b"current").hexdigest()[:16]
        browser_url = f"https://longevityworldcup.com/js/icons.js?v={version}"
        result, _ = self.run_script_probe(stale_url=browser_url)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("content differs from the verified artifact: icons.js", result.stderr)

    def test_existing_registrations_must_receive_current_bytes_at_the_previous_worker_url(self):
        current = hashlib.sha256(b"current").hexdigest()[:16]
        previous = hashlib.sha256(b"stale").hexdigest()[:16]
        worker = "https://longevityworldcup.com/js/web-push-worker.js?v="
        for version in ("", current, previous):
            with self.subTest(version=version):
                result, requests = self.run_script_probe(version)
                self.assertEqual(0, result.returncode, result.stderr)
                expected = [f"https://longevityworldcup.com/js/icons.js?v={current}", worker + current]
                if version == previous:
                    expected.extend([worker + previous, "Service-Worker: script", "Cache-Control: max-age=0"])
                self.assertCountEqual(expected, requests)

        result, _ = self.run_script_probe(previous, stale_url=worker + previous)
        self.assertNotEqual(0, result.returncode)
        self.assertIn(f"web-push-worker.js?v={previous}", result.stderr)


class PublicProbeTests(unittest.TestCase):
    def test_public_get_checks_json_and_status_in_addition_to_cors(self):
        public = headers(Content_Type="application/json", Access_Control_Allow_Origin="*", Cache_Control="public, no-cache")
        verify("GET", "/api/data/flags", "200", public, b'["Hungary"]', SHA)
        verify("GET", "/api/events", "200", public, b'[]', SHA)
        conflicting = headers(Content_Type="application/json", Access_Control_Allow_Origin="*")
        conflicting["Content-Type"] = "text/html"
        with self.assertRaisesRegex(ValueError, "application/json"):
            verify("GET", "/api/events", "200", conflicting, b"[]", SHA)
        for path, status, body in [("/api/events", "301", b'[]'), ("/api/events", "200", b'{"error":true}'),
                                   ("/api/events", "200", b'[{}]'), ("/api/data/flags", "200", b'[]'),
                                   ("/api/data/flags", "200", b'["  "]'),
                                   ("/api/data/flags", "200", b'<html/>')]:
            with self.subTest(path=path, status=status, body=body), self.assertRaises(ValueError):
                verify("GET", path, status, public, body, SHA)
        public["Access-Control-Allow-Origin"] = "*"
        with self.assertRaisesRegex(ValueError, "exactly one"):
            verify("GET", "/api/events", "200", public, b'[]', SHA)

    def test_event_feed_requires_distinct_public_records_with_the_documented_fields(self):
        public = headers(Content_Type="application/json", Access_Control_Allow_Origin="*", Cache_Control="public, no-cache")
        event = dict(Id="not-a-uuid", Type=0, Text="Update", OccurredAt="2026-10-25T14:10:37.1012345Z",
                     Relevance=3.5, VisibleOnWebsite=True)

        def check(other):
            verify("GET", "/api/events", "200", public, json.dumps([event, other]).encode(), SHA)

        other = dict(event, Id="another", Type=22, ArticlePath="/highlights/another")
        check(other)
        for invalid in (dict(Id="id-only"), event, dict(other, Id=None), dict(other, Id=" "),
                        dict(other, Text=None), dict(other, OccurredAt=""), dict(other, Relevance=True),
                        dict(other, Type="0"), dict(other, VisibleOnWebsite=False), dict(other, VisibleOnWebsite=1)):
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, "Event"):
                check(invalid)
        for invalid in (float("nan"), float("inf"), float("-inf")):
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, "JSON number"):
                check(dict(other, Relevance=invalid))

    def test_public_events_must_revalidate_even_when_the_feed_is_empty(self):
        for policy in ("public, max-age=604800", "x-no-cache", ""):
            public = headers(Content_Type="application/json", Access_Control_Allow_Origin="*", Cache_Control=policy)
            with self.subTest(policy=policy), self.assertRaisesRegex(ValueError, "Cache-Control"):
                verify("GET", "/api/events", "200", public, b'[]', SHA)

    def test_preflight_requires_exact_tokens_and_status(self):
        fields = dict(Access_Control_Allow_Origin="*", Access_Control_Allow_Methods="GET, POST",
                      Access_Control_Allow_Headers="X-ID, Content-Type")
        verify("OPTIONS", "/api/data/pheno-age", "204", headers(**fields), None, SHA, "POST")
        for status, options in [("302", {}), ("204", dict(Access_Control_Allow_Methods="X-POST")),
                                ("204", dict(Access_Control_Allow_Methods="post")),
                                ("204", dict(Access_Control_Allow_Headers="x-content-type-options"))]:
            with self.subTest(options=options), self.assertRaises(ValueError):
                verify("OPTIONS", "/api/data/pheno-age", status, headers(**dict(fields, **options)), None, SHA, "POST")

    def test_404_directives_must_be_whole_tokens_on_get_and_head(self):
        fields = dict(X_Robots_Tag="noindex, nofollow", Cache_Control="no-store")
        body = b"<title>404 Not Found - Longevity World Cup</title>"
        for method in ("HEAD", "GET"):
            verify(method, "/missing", "404", headers(**fields), body if method == "GET" else None, SHA)
            for options in [dict(X_Robots_Tag="noindexing"), dict(Cache_Control="x-no-store"), dict(Location="/")]:
                with self.subTest(method=method, options=options), self.assertRaises(ValueError):
                    verify(method, "/missing", "404", headers(**dict(fields, **options)), body, SHA)
        with self.assertRaisesRegex(ValueError, "proxy replaced"):
            verify("GET", "/missing", "404", headers(**fields), b"nginx", SHA)
