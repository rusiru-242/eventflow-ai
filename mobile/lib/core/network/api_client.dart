import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../auth/secure_store.dart';
import '../auth/token_manager.dart';
import '../env/env.dart';
import 'auth_interceptor.dart';

/// The API's address. Overridden in tests.
final apiBaseUrlProvider = Provider<String>((ref) => Env.apiBaseUrl);

/// Replaces the network in tests; null uses the platform's HTTP stack.
final httpAdapterProvider = Provider<HttpClientAdapter?>((ref) => null);

Dio _newDio(Ref ref) {
  final dio = Dio(
    BaseOptions(
      baseUrl: ref.watch(apiBaseUrlProvider),
      connectTimeout: const Duration(seconds: 10),
      receiveTimeout: const Duration(seconds: 20),
      // X-Client: mobile makes the API exchange the refresh token in the body instead of a cookie.
      headers: {'Accept': 'application/json', 'X-Client': 'mobile'},
    ),
  );
  final adapter = ref.watch(httpAdapterProvider);
  if (adapter != null) dio.httpClientAdapter = adapter;
  ref.onDispose(dio.close);
  return dio;
}

final tokenManagerProvider = Provider<TokenManager>(
  (ref) => TokenManager(_newDio(ref), ref.watch(secureStoreProvider)),
);

/// The HTTP client for the EventFlow API, the only server the app talks to. Nothing logs requests or bodies.
final dioProvider = Provider<Dio>((ref) {
  final dio = _newDio(ref);
  dio.interceptors.add(AuthInterceptor(dio, ref.watch(tokenManagerProvider)));
  return dio;
});
