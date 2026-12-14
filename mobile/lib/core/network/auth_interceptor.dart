import 'package:dio/dio.dart';

import '../auth/token_manager.dart';

/// Adds the bearer token and, on 401, refreshes once (shared by all waiting requests) and repeats the request.
class AuthInterceptor extends Interceptor {
  AuthInterceptor(this._dio, this._tokens);

  /// Request option: an anonymous call (sign in, register, ...): no token, no refresh.
  static const anonymous = 'anonymous';

  static const _sent = 'sentToken';
  static const _retried = 'retried';

  final Dio _dio;
  final TokenManager _tokens;

  @override
  Future<void> onRequest(RequestOptions options, RequestInterceptorHandler handler) async {
    if (options.extra[anonymous] != true) {
      if (_tokens.accessToken == null) await _tokens.refresh(); // back online after an offline start
      final token = _tokens.accessToken;
      if (token != null) {
        options.headers['Authorization'] = 'Bearer $token';
        options.extra[_sent] = token;
      }
    }
    handler.next(options);
  }

  @override
  Future<void> onError(DioException err, ErrorInterceptorHandler handler) async {
    final options = err.requestOptions;
    if (err.response?.statusCode != 401 || options.extra[anonymous] == true || options.extra[_retried] == true) {
      return handler.next(err);
    }
    // Another request may have refreshed while this one was on its way: then just repeat with the new token.
    final current = _tokens.accessToken;
    if (current == null || current == options.extra[_sent]) {
      if (await _tokens.refresh() != RefreshOutcome.refreshed) return handler.next(err);
    }
    options.extra[_retried] = true;
    try {
      handler.resolve(await _dio.fetch<dynamic>(options));
    } on DioException catch (e) {
      handler.next(e);
    }
  }
}
