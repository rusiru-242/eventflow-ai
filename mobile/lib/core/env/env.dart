import 'package:flutter/foundation.dart';

/// Compile-time configuration supplied with `--dart-define` (or `--dart-define-from-file=env/<name>.json`).
///
/// Never pass secrets through dart-define: they are embedded in the app binary.
abstract final class Env {
  static const String apiBaseUrl = String.fromEnvironment('API_BASE_URL');

  /// Hosts a development build may call over plain HTTP: the emulator's alias for the host machine, and loopback
  /// (a physical device reaches the host with `adb reverse`).
  static const Set<String> _localHosts = {'10.0.2.2', 'localhost', '127.0.0.1'};

  /// Why [url] cannot be used, or null. Release builds need HTTPS; development builds may use HTTP to a local host.
  static String? configError({String url = apiBaseUrl, bool release = kReleaseMode}) {
    if (url.isEmpty) return 'API_BASE_URL is not configured (use --dart-define).';
    final uri = Uri.tryParse(url);
    if (uri == null || uri.host.isEmpty) return 'API_BASE_URL is not a valid URL.';
    if (uri.scheme == 'https') return null;
    if (uri.scheme == 'http' && !release && _localHosts.contains(uri.host)) return null;
    return 'API_BASE_URL must use HTTPS.';
  }
}
