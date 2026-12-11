# EventFlow AI — Mobile

Flutter app (Riverpod, GoRouter, Dio). It talks only to the EventFlow ASP.NET Core API.

```bash
flutter pub get
# Android emulator (the host machine is 10.0.2.2, not localhost):
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000
# iOS simulator / web / desktop:
flutter run --dart-define=API_BASE_URL=http://localhost:5000

flutter analyze
flutter test
```

Plain HTTP to `10.0.2.2`/`localhost` is allowed in **Android debug builds only**
(`android/app/src/debug/res/xml/network_security_config.xml`). Release builds must use HTTPS.
For `flutter run -d chrome`, add the web origin to the API's `Cors:AllowedOrigins`.
