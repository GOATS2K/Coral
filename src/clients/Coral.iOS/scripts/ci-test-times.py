#!/usr/bin/env python3
# Prints how long the tests in an .xcresult took as one GitHub Actions notice: each UI test, the unit tests together,
# and (with the step's own seconds as the argument) the time outside the tests (install, start, gaps). Annotations
# can be read without signing in to GitHub; job logs can't.
#   xcrun xcresulttool get test-results tests --path smoke.xcresult | scripts/ci-test-times.py [seconds in all]
import json, sys

def cases(node):
    if node.get("nodeType") == "Test Case":
        yield node
    for c in node.get("children", []):
        yield from cases(c)

def bundles(node):
    if node.get("nodeType") in ("Unit test bundle", "UI test bundle"):
        yield node
    else:
        for c in node.get("children", []):
            yield from bundles(c)

parts, total = [], 0.0
for n in json.load(sys.stdin).get("testNodes", []):
    for b in bundles(n):
        secs = [(c.get("name", "?"), c.get("durationInSeconds") or 0.0) for c in cases(b)]
        total += sum(s for _, s in secs)
        if b["nodeType"] == "UI test bundle":
            parts += [f"{name.removesuffix('()')} {s:.0f} s" for name, s in secs]
        else:
            parts.append(f"{b.get('name', 'unit tests')} {sum(s for _, s in secs):.0f} s")

line = f"Test times: {', '.join(parts) or 'none'}"
if len(sys.argv) > 1:
    line += f". Tests {total:.0f} s of {float(sys.argv[1]):.0f} s"
print(f"::notice::{line}")
