/// Compile-time configuration supplied with `--dart-define`.
///
/// Example:
///   flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000
///
/// The Android emulator reaches the host machine through `10.0.2.2`, not
/// `localhost`. iOS simulators, desktop and web can use `http://localhost:5000`.
/// Never pass secrets through dart-define: they are embedded in the app binary.
abstract final class Env {
  static const String apiBaseUrl = String.fromEnvironment('API_BASE_URL');

  static bool get isApiConfigured => apiBaseUrl.isNotEmpty;
}
