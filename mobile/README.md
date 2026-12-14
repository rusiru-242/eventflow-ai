# EventFlow AI — Mobile

The Flutter app for attendees, organizers and approvers (Riverpod, GoRouter, Dio). It talks only to the EventFlow
ASP.NET Core API, never to the database or the AI service. Flutter 3.47.5, Android and iOS.

## What it does

| Who | Screens |
|---|---|
| Everyone | Sign in, register (attendee), e-mail confirmation, forgot/reset password, discover and search events, notifications (live), account, preferences, sessions and devices |
| Attendee | Event detail, register / waitlist / cancel, My tickets with QR (works offline once loaded) |
| Organizer | My events, event overview (registrations, approval, budget, readiness), registrations, QR check-in |
| Approver | Inbox, request detail (summary, budget and rule results, quorum, readiness), approve / request changes / reject, override |

The bottom bar is built from the permissions in `GET /api/v1/me`. The API checks every request; hiding a tab is not
security.

Confirmation and reset e-mails link to the web app. Open the link there, or paste it into the app.

## Run it

Start the API first (see [backend/README](../backend/README.md)). The API address is compiled in with
`--dart-define`; the files in `env/` hold the common values. Never put a secret in them: they end up inside the app.

### Android emulator

The emulator reaches the computer at `10.0.2.2`.

```bash
flutter pub get
flutter run --dart-define-from-file=env/emulator.json
```

### Physical Android phone (USB)

Turn on USB debugging, then forward the phone's `localhost:5000` to the computer:

```bash
adb reverse tcp:5000 tcp:5000
flutter run --dart-define-from-file=env/device.json
```

Do this again after reconnecting the cable. No firewall rule or LAN address is needed.

### Release builds

Release builds refuse anything but HTTPS. Copy `env/release.example.json`, set the API's public address and build:

```bash
flutter build apk --release --dart-define-from-file=env/release.json
```

Release signing is not set up yet (the Android project still signs with the debug key), so do not distribute these
builds.

### Flavors

There are no Android product flavors or iOS schemes: one app, one dart-define file per environment.

## Tests

```bash
dart format --output=none --set-exit-if-changed lib test integration_test test_driver
flutter analyze
flutter test                                             # unit and widget tests
flutter test integration_test/flows_test.dart -d <device>   # sign in → register → ticket; check-in (fake API and camera)
```

A debug Android build needs several GB of free disk space.

### Against a real API

`integration_test/real_api_test.dart` runs the three roles against a running API and saves screenshots to
`docs/screenshots/phase-12/`. It changes data, so use a **throwaway** database with the demo seed, never a shared one.
The demo event is two weeks ahead, so widen the check-in window for the run.

```bash
# API: throwaway PostgreSQL + migrations + `seed --demo`, with CheckIn__OpensMinutesBeforeStart=43200, on :5055
adb reverse tcp:5055 tcp:5055
flutter drive --driver=test_driver/integration_test.dart --target=integration_test/real_api_test.dart \
  -d <device> --dart-define=API_BASE_URL=http://localhost:5055 --dart-define=E2E_PASSWORD=<demo password>
```

Without `E2E_PASSWORD` the test is skipped. The ticket screenshots contain a QR code: redact it before committing.

## Security notes

- The refresh token is kept only in secure storage (Keychain / Keystore); the access token only in memory.
- Signing out, or a refused refresh token, clears everything the app stored.
- Plain HTTP to `10.0.2.2` / `localhost` is allowed in **Android debug builds only**.
- The app switcher shows a blank cover, not the app's content.

## Push notifications

Not delivered yet. The app has the boundary (`PushTokenProvider`, a no-op until Firebase is added in Phase 19) and
registers a device with `POST /api/v1/me/devices` once a provider returns a token.
