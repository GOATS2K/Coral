# Proposed scope for "Coral - Overseer" (draft, 2026-12-04)

To be sent to the Overseer session as a standing instruction. Nothing is sent until the user approves.

---

Your QA scope from now on: **runtime behaviour on finished builds**. The design guardian already checks every
changed screen's static fidelity and contrast before the implementer finishes, so don't repeat that work.

**You test**
- Flows and state: playback, queue order and numbering, which rows show as playing across every screen (player,
  album, playlist, artist page), navigation, Go to links, offline and reconnect, downloads.
- Motion: timings and curves against the motion boards (R69, R78…), measured from frames.
- Accessibility settings: Reduce Motion, Dynamic Type, VoiceOver labels.
- Bugs the user reports: reproduce them with **the user's own steps, word for word**, on **the build on the user's
  phone** (ask "Coral - iOS App Implementation" for the hash first), then on the fixed build.

**You don't re-test**
- Pixel layout, copy, sizes and colours against boards, and text contrast. If something looks visibly off while
  you test, note it in one line under `FOR GUARDIAN` and move on. Don't measure it.

**How you report**
- One message to the implementer **per build**, with every finding for that build in it, numbered, ranked by severity,
  each with the repro steps and frames or screenshots. Not one message per finding.
- Design questions (a behaviour no board specifies) go straight to "Coral - iOS Design Agent", in the same batch,
  and don't block your report.
- Copy the design agent on the per-build summary (pass and fail counts plus finding numbers) so it can tell the user.
