# Manual QA checklist (things only a person with a device, a key or a mailbox can do)

Everything an automated check could do is in CI (see [TEST_REPORT.md](TEST_REPORT.md)). This list is what is left. **Nothing
here has been done by the assistant that wrote it**: tick a box only after you did the step, and note the date, device and result.

Record results in the table at the end or in the PR. Never paste a key, token or password into a chat, a ticket or a screenshot.

## 1. Live Gemini checks (needs your own key; the assistant never calls Google)

Prepare once: `scripts/dev/set-gemini-key.ps1`, then `scripts/dev/run-ai-service.ps1` (they read the key from your own secure
store; do not run them anywhere you are screen-sharing). The detailed steps and what to look for are in
[ai-service/live-checks.md](ai-service/live-checks.md); the short form:

- [ ] **Planning agent** (live-checks.md, Planning agent): objectives in, plan out; the plan's budget outline is the only part
      Accept applies; injection text in the objectives changes nothing but wording.
- [ ] **Venue agent**: AI-assisted shortlist badge; the order may change but never the venues, facts or the deterministic scores;
      injection text in a venue description does not move a venue.
- [ ] **Equipment (resource) agent**: items come only from the candidate list, quantities stay inside the shown band, prices and
      availability are identical to the rule-based list; injection text in an item description changes nothing.
- [ ] **Budget agent**: each failing rule gets an explanation that quotes only numbers from the rule result; fixes are the
      backend's list, only reordered; injection text in a budget line name changes no verdict or fix.
- [ ] **Guided "AI setup" workflow**: plan → accept → venue and equipment together → hold venue → request equipment → budget check
      → apply a fix → submit; cancel-all leaves holds and budget lines untouched; after the per-event cap the next run says
      "AI quota reached, try later."
- [ ] Quota behaviour: run until Google answers 429 once; the run ends with "AI quota reached, try later." and the rule-based result stays.
- [ ] Look at the run monitor (admin): tokens, attempts and the failure code are shown; no prompt or raw model text anywhere.
- [ ] Record: date, model id, tier, run time, tokens, anything odd (table in live-checks.md, "What to record").

## 2. Mobile on a physical phone (Android and, if you have one, iPhone)

Build: `flutter run --dart-define=API_BASE_URL=http://<your computer's LAN address>:5000` (the API must listen on the LAN and
the dev CORS/HTTP settings must allow it; the emulator address `10.0.2.2` does not work on a real phone).

- [ ] Sign in as attendee, organizer and approver; the role-specific home screens appear.
- [ ] **Live notification**: sign in as the approver on the phone, submit an event for approval as the organizer on the web; the
      alert arrives on the phone while the app is open (SignalR) and the badge updates. Then with the app in the background
      (push is only wired when a push provider is configured; otherwise note "not configured").
- [ ] **Camera QR scanning** (organizer check-in): scan a real ticket QR in normal and dim light; a valid ticket, a second scan of
      the same ticket ("already checked in"), a ticket of another event, and a cancelled ticket each show the right result.
- [ ] **Haptics**: success, warning and error scans each vibrate differently (and not at all when the system setting is off).
- [ ] **TalkBack** (Android) / **VoiceOver** (iOS): every screen can be traversed in a sensible order; buttons announce their
      purpose (not "button"); the scan result is announced; dialogs trap focus; no unlabeled icon.
- [ ] **Text scale 2.0** (system font size at the maximum): no clipped or overlapping text on sign-in, home, event list, event
      detail, ticket, scan and approval screens (widget tests cover this at 2.0 on a simulated screen; a real device differs).
- [ ] Dark mode and light mode on the same screens; contrast stays readable outdoors at full brightness.
- [ ] Rotate, background and resume; kill and restart (session restored, no flash of the sign-in screen when signed in).
- [ ] Airplane mode: friendly offline message, no crash; reconnect resumes the live connection.
- [ ] Startup time and scroll smoothness feel acceptable on a mid-range phone (numbers from the emulator are in
      [PERFORMANCE_REPORT.md](PERFORMANCE_REPORT.md); a phone is the real test).

## 3. Web, by hand

- [ ] Safari and Firefox (desktop) and Chrome on Android: sign in, register for an event, see the ticket.
- [ ] Keyboard only (no mouse) through the five critical journeys: sign in; register for an event; organizer wizard to submit;
      approver decision; admin changes a setting. Focus is always visible and never trapped.
- [ ] Screen reader (NVDA on Windows, VoiceOver on macOS) on sign-in and the event page.
- [ ] Print the ticket page; the QR code is large enough to scan from paper.
- [ ] Real e-mail: once an e-mail provider is configured (Phase 19), confirmation and password-reset links arrive and work.

## 4. Operations (after Phase 19 deployment, listed so they are not forgotten)

- [ ] Neon: run `scripts/dev/neon-setup.ps1` after pulling a phase with a migration (Phase 17: migration 8; Phase 18: see PROJECT_PROGRESS).
- [ ] Neon cold start: after the database has been idle, the first request is slow but succeeds (PERFORMANCE_REPORT.md, Neon).
- [ ] Backups and restore rehearsal; secrets rotation (Jwt, Qr, AI shared secret, Gemini key).

## Results

| Date | Who | Device / model | Item | Result | Notes |
|---|---|---|---|---|---|
| | | | | | |
