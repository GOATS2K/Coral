#!/usr/bin/env python3
"""Main-thread CPU per push and pop from a NavigationPerfUITests run (CORAL_TEST_PERF_DIR).

    python3 -I scripts/perf-report.py <dir>

main-thread.txt has "<unix time> <cumulative main-thread CPU ms>" every 50 ms (MainThreadMeter); marks.txt has
"<unix time> push|pop|end" from the test. A push lasts from its mark to the next pop mark, a pop to the next mark.
The first push and pop (the warm-up) are left out.
"""
import bisect
import statistics
import sys

d = sys.argv[1]
log = [tuple(map(float, l.split())) for l in open(f"{d}/main-thread.txt") if len(l.split()) == 2]
log = [(t, c) for t, c in log if c >= 0]
marks = [(float(t), w) for t, w in (l.split() for l in open(f"{d}/marks.txt") if l.strip())]
times = [t for t, _ in log]


def cpu(at):
    i = bisect.bisect_left(times, at)
    if i <= 0: return log[0][1]
    if i >= len(log): return log[-1][1]
    (t0, c0), (t1, c1) = log[i - 1], log[i]
    return c0 + (c1 - c0) * (at - t0) / (t1 - t0)


out = {"push": [], "pop": []}
for (t, w), (t2, _) in list(zip(marks, marks[1:]))[2:]:
    if w in out: out[w].append((cpu(t2) - cpu(t), t2 - t))
for w, v in out.items():
    if not v: continue
    ms = [c for c, _ in v]
    print(f"{w}: {len(v)} transitions, main thread median {statistics.median(ms):.0f} ms, mean {statistics.mean(ms):.0f} ms, "
          f"max {max(ms):.0f} ms; main-thread share of the transition's time {sum(ms) / 1000 / sum(s for _, s in v):.0%}")
