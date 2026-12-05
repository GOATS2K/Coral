#!/usr/bin/env python3
# Prints each failed test in an .xcresult as a GitHub Actions error annotation, with its failure messages, so a
# failure can be read without signing in to GitHub (job logs and artifacts need a login; annotations don't).
#   xcrun xcresulttool get test-results tests --path smoke.xcresult | scripts/ci-test-failures.py
import json, sys

def walk(node, out):
    if node.get("nodeType") == "Test Case" and node.get("result") == "Failed":
        messages = [c.get("name", "") for c in node.get("children", []) if c.get("nodeType") == "Failure Message"]
        out.append((node.get("name", "?"), messages))
    for c in node.get("children", []):
        walk(c, out)

failed = []
for n in json.load(sys.stdin).get("testNodes", []):
    walk(n, failed)
for name, messages in failed:
    detail = " | ".join(m.replace("\n", " ") for m in messages) or "no failure message"
    print(f"::error title={name} failed::{detail}")
if not failed:
    print("::error::xcodebuild failed but the result bundle has no failed test (setup or launch failure?)")
