import 'package:dio/dio.dart';

import 'secure_store.dart';

enum RefreshOutcome {
  /// A new access token is in memory.
  refreshed,

  /// The API refused the refresh token (expired, revoked or reused): the user is signed out.
  ended,

  /// The API could not be asked (offline, 5xx, rate limited): the session is kept.
  unavailable,
}

/// The tokens of the current session. The access token lives only in memory; the refresh token only in secure storage.
///
/// Refreshing is single-flight: the API rotates the refresh token on every use and treats a second use of an old one as
/// theft (the whole session ends), so two requests must never refresh at once.
class TokenManager {
  TokenManager(this._dio, this._store);

  /// A client without the auth interceptor.
  final Dio _dio;
  final SecureStore _store;

  String? _accessToken;
  Future<RefreshOutcome>? _inFlight;

  /// Bumped by [clear]: a refresh that started before a sign-out must not bring the session back.
  int _generation = 0;

  void Function()? onSessionEnded;

  String? get accessToken => _accessToken;

  Future<bool> get hasSession async => await _store.read(StoreKeys.refreshToken) != null;

  Future<void> save(Map<String, dynamic> tokens) async {
    final refresh = tokens['refreshToken'];
    if (refresh is String) await _store.write(StoreKeys.refreshToken, refresh);
    _accessToken = tokens['accessToken'] as String;
  }

  Future<void> clear() async {
    _generation++;
    _accessToken = null;
    await _store.clear();
  }

  Future<RefreshOutcome> refresh() => _inFlight ??= _refresh().whenComplete(() {
    _inFlight = null;
  });

  Future<RefreshOutcome> _refresh() async {
    final generation = _generation;
    final token = await _store.read(StoreKeys.refreshToken);
    if (token == null) return RefreshOutcome.ended;
    try {
      final response = await _dio.post<Map<String, dynamic>>('/api/v1/auth/refresh', data: {'refreshToken': token});
      if (generation != _generation) return RefreshOutcome.ended;
      await save(response.data!);
      return RefreshOutcome.refreshed;
    } on DioException catch (e) {
      final status = e.response?.statusCode;
      if (status != 401 && status != 400) return RefreshOutcome.unavailable;
      if (generation == _generation) {
        await clear();
        onSessionEnded?.call();
      }
      return RefreshOutcome.ended;
    }
  }
}
