# Manual checklist (what only a person, a phone, a key or a mailbox can do)

Everything a machine could check is automated: CI, the deployed-host suite in [QA_STAGING.md](QA_STAGING.md) and [TEST_REPORT.md](TEST_REPORT.md).
This list is the rest, **in the order to do it**. Tick a box only after you did the step. Never paste a key, token, password or connection string into a chat, ticket or screenshot.
When done, fill in [QA_REPORT_TEMPLATE.md](QA_REPORT_TEMPLATE.md) and send that back.

## A. Phone (Android first; iPhone only if you have one and a build for it)
Needs a release build signed with your key (or the debug key for a trial): `flutter build apk --release --dart-define=API_BASE_URL=https://<your web host>` in `mobile/`.
1. [ ] **Install** the APK (`adb install -r build/app/outputs/flutter-apk/app-release.apk` or copy the file). It opens without a crash. Note the phone model and Android version.
2. [ ] **Sign in** as an attendee, then sign out, then as an organizer. Wrong password gives a plain message. After a kill and restart you are still signed in with no flash of the sign-in screen.
3. [ ] **Offline ticket:** register for an event, open the ticket (QR visible), switch on airplane mode, reopen the ticket: it still shows; other screens show a friendly offline message, not a crash. Switch it off: data returns.
4. [ ] **QR check-in** (organizer or venue manager phone, a second device or print showing a real ticket QR): valid ticket, the same ticket again ("already checked in"), another event's ticket, a cancelled ticket. Each shows the right result, in normal and dim light.
5. [ ] **Haptics:** success, warning and error scans feel different; silent when the system setting is off.
6. [ ] **TalkBack** (Settings, Accessibility): sign in, home, event list, ticket and scan screens can be traversed in a sensible order; buttons say what they do; the scan result is spoken; no unlabeled icon.
7. [ ] **Large text:** system font size at maximum: nothing clipped or overlapping on sign-in, home, tickets and scan.
8. [ ] **Live notifications:** attendee phone open in the app; on the web submit/approve something that notifies that user. The alert and badge appear within a few seconds. (Background push is **not** in v1.0: FCM is v1.1. Note "no push when closed" as expected.)
9. [ ] **Feel:** cold start and scrolling on a mid-range phone feel acceptable (say "ok" or describe the lag; emulator numbers are in [PERFORMANCE_REPORT.md](PERFORMANCE_REPORT.md)).

## B. Web by hand (5 minutes each)
10. [ ] Safari or Firefox desktop and Chrome on a phone: sign in, register, see the ticket.
11. [ ] Keyboard only (no mouse): sign in, register for an event, organizer wizard up to submit, approver decision, admin changes a setting. Focus is always visible, never trapped.
12. [ ] A screen reader (NVDA or VoiceOver) on the sign-in page and an event page.
13. [ ] Print a ticket page: the QR is large enough to scan from paper.

## C. Mail (only once a sender domain is verified; until then expect "not configured")
14. [ ] Register a new account with a real mailbox: the confirmation mail arrives (check spam) and the link works. Then the password-reset mail and link.
15. [ ] Admin, System health: e-mail shows configured and no dead letters.

## D. Live AI (needs your Gemini key: [ai-service/live-checks.md](ai-service/live-checks.md))
16. [ ] One run per agent, as in that file.

## E. Operations
17. [ ] After a phase with a migration, run `scripts/db/neon-setup.ps1 -VerifyOnly` (see [NEON_SETUP.md](NEON_SETUP.md)).
18. [ ] First request after the database slept is slow but succeeds.
19. [ ] Backup and restore rehearsal, and one secret rotation (Jwt, Qr, AI shared secret, Gemini key) following [RUNBOOK.md](RUNBOOK.md).

## What cannot be verified without a device or the live host
Install and run on real hardware, TalkBack and VoiceOver, camera scanning quality, haptics, startup and jank, background behaviour, real e-mail delivery, the live AI provider's output quality, Render-specific behaviour (private networking, proxy ranges, cold starts).
