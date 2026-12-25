#!/usr/bin/env python3
"""Release notes for TestFlight ("What to Test"), from pull request titles (docs/pr-titles.md).

  scripts/testflight-notes.py changed <build>      "yes" when HEAD has an app change that TestFlight doesn't, else "no"
  scripts/testflight-notes.py write <build>        the notes for HEAD as <build>, since the last build in TestFlight
  scripts/testflight-notes.py set <build> <file>   waits until App Store Connect has <build>, then sets its notes

testflight.sh runs all three. `set` also works by hand, to change the notes of a build.
The notes list the pull requests that change what is built into the app (app-paths.txt), with the list directly under
"Changelog" in their descriptions. Those with the label `internal` stay out. "iOS" becomes "the app" (in_app). A build number is main's first-parent commit count
(version.sh), so the last build's number gives its commit.
Needs ASC_KEY_PATH, ASC_KEY_ID and ASC_ISSUER_ID (App Store Connect API key), and gh signed in.
Test: testflight.test.py.
"""
import base64
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

API = "https://api.appstoreconnect.apple.com"
BUNDLE_ID = "app.coral.ios"
REPO = "GOATS2K/Coral"
PATHS_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "app-paths.txt")
MAX_LENGTH = 4000  # App Store Connect's limit for "What to Test"
WAIT_MINUTES = 40


def run(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True).stdout


# App Store Connect

def b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=")


def raw_signature(der):
    """openssl's DER signature (two integers) as the 64 bytes a JWT wants."""
    out, i = b"", 2
    for _ in range(2):
        length = der[i + 1]
        out += der[i + 2:i + 2 + length].lstrip(b"\0").rjust(32, b"\0")
        i += 2 + length
    return out


def token():
    now = int(time.time())
    head = {"alg": "ES256", "kid": os.environ["ASC_KEY_ID"], "typ": "JWT"}
    body = {"iss": os.environ["ASC_ISSUER_ID"], "iat": now, "exp": now + 600, "aud": "appstoreconnect-v1"}
    text = b".".join(b64(json.dumps(part).encode()) for part in (head, body))
    der = subprocess.run(["openssl", "dgst", "-sha256", "-sign", os.environ["ASC_KEY_PATH"]],
                         input=text, check=True, capture_output=True).stdout
    return (text + b"." + b64(raw_signature(der))).decode()


def asc(method, path, body=None, **query):
    url = API + path + ("?" + urllib.parse.urlencode(query) if query else "")
    request = urllib.request.Request(url, method=method, data=json.dumps(body).encode() if body else None, headers={
        "Authorization": "Bearer " + token(), "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=60) as answer:
        return json.load(answer)


def app():
    return asc("GET", "/v1/apps", **{"filter[bundleId]": BUNDLE_ID})["data"][0]


def last_build(before):
    """The newest build number in TestFlight below `before`; None when there is none."""
    builds = asc("GET", "/v1/builds", **{"filter[app]": app()["id"], "sort": "-uploadedDate", "limit": 50})["data"]
    numbers = [int(b["attributes"]["version"]) for b in builds
               if b["attributes"]["processingState"] in ("VALID", "PROCESSING") and b["attributes"]["version"].isdigit()]
    return max((n for n in numbers if n < before), default=None)


# The changes

def app_paths():
    with open(PATHS_FILE, encoding="utf-8") as f:
        return [":/" + line.strip() for line in f if line.strip() and not line.startswith("#")]


def app_changes(last):
    """The subjects of the app's changes in HEAD after build `last`; only HEAD's without one."""
    commits = run("git", "rev-list", "--first-parent", "--reverse", "HEAD").split()
    start = commits[last - 1] if last and last <= len(commits) else None
    return run("git", "log", "--first-parent", "--format=%s", *([f"{start}..HEAD"] if start else ["-1"]),
               "--", *app_paths()).splitlines()


# The notes

def changelog(body):
    """The list directly under a "Changelog" heading in a pull request's description. It ends at the first other text."""
    lines, on = [], False
    for line in (body or "").splitlines():
        if re.match(r"^\s*(#+\s*|\*\*)?Changelog(\*\*)?:?(\*\*)?\s*$", line, re.I):
            on = True
        elif not on or not line.strip():
            continue
        elif m := re.match(r"^\s*[-*]\s+(.+)", line):
            lines.append(m[1].strip())
        elif lines and re.match(r"^\s+[^\s<#]", line):  # an indented line goes on with the bullet above it
            lines[-1] += " " + line.strip()
        else:
            on = False
    return lines


def in_app(line):
    """TestFlight only has the iPhone app, so its notes say "the app" where a title says "iOS" (but "iOS 27" stays)."""
    line = re.sub(r"\bthe (iOS|iPhone) app\b", "the app", line, flags=re.I)
    line = re.sub(r"\b(on|in) iOS\b(?! ?\d)", "in the app", line)
    line = re.sub(r"\biOS\b(?! ?\d)", "the app", line)
    return line[:1].upper() + line[1:]


def compose(changes):
    changes = list(dict.fromkeys(in_app(c) for c in changes))
    fixes = [c for c in changes if re.match(r"fix", c, re.I)]
    features = [c for c in changes if c not in fixes]
    parts = [title + "\n" + "\n".join("• " + line for line in lines)
             for title, lines in (("Features", features), ("Bug fixes", fixes)) if lines]
    text = "\n\n".join(parts) or "This build has no changes you would notice."
    while len(text) > MAX_LENGTH:
        text = text[:text.rindex("\n")]
    return text


def write(build):
    changes = []
    for subject in app_changes(last_build(build)):
        m = re.match(r"Merge pull request #(\d+) ", subject) or re.search(r"\(#(\d+)\)$", subject)
        if not m:
            continue
        pr = json.loads(run("gh", "api", f"repos/{REPO}/pulls/{m[1]}"))
        if any(label["name"] == "internal" for label in pr["labels"]):
            continue
        changes += [c for c in [pr["title"], *changelog(pr["body"])] if c not in changes]
    return compose(changes)


def set_notes(build, text):
    a = app()
    deadline = time.time() + WAIT_MINUTES * 60
    while True:
        found = asc("GET", "/v1/builds", **{"filter[app]": a["id"], "filter[version]": str(build)})["data"]
        if found:
            break
        if time.time() > deadline:
            sys.exit(f"App Store Connect doesn't list build {build} after {WAIT_MINUTES} minutes.")
        time.sleep(20)
    build_id = found[0]["id"]
    texts = asc("GET", f"/v1/builds/{build_id}/betaBuildLocalizations")["data"]
    for t in texts:
        asc("PATCH", f"/v1/betaBuildLocalizations/{t['id']}", {"data": {
            "type": "betaBuildLocalizations", "id": t["id"], "attributes": {"whatsNew": text}}})
    if not texts:
        asc("POST", "/v1/betaBuildLocalizations", {"data": {
            "type": "betaBuildLocalizations",
            "attributes": {"locale": a["attributes"]["primaryLocale"], "whatsNew": text},
            "relationships": {"build": {"data": {"type": "builds", "id": build_id}}}}})


def main():
    args = sys.argv[1:]
    if len(args) == 2 and args[0] == "changed":
        build = int(args[1])
        last = last_build(build + 1)  # `build` itself counts: a second run uploads nothing
        print("yes" if last is None or app_changes(last) else "no")
    elif len(args) == 2 and args[0] == "write":
        print(write(int(args[1])))
    elif len(args) == 3 and args[0] == "set":
        with open(args[2], encoding="utf-8") as f:
            set_notes(int(args[1]), f.read().strip())
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    try:
        main()
    except urllib.error.HTTPError as e:
        sys.exit(f"App Store Connect answered {e.code}: {e.read().decode(errors='replace')[:1000]}")
    except subprocess.CalledProcessError as e:
        sys.exit(f"{e.cmd[0]} failed: {e.stderr if isinstance(e.stderr, str) else e.stderr.decode(errors='replace')}")
