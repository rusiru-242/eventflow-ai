import 'dart:async';
import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../network/api_client.dart';
import '../network/api_exception.dart';
import '../network/auth_interceptor.dart';
import 'me.dart';
import 'secure_store.dart';
import 'token_manager.dart';

sealed class SessionState {
  const SessionState();
}

class SessionLoading extends SessionState {
  const SessionLoading();
}

class SignedOut extends SessionState {
  const SignedOut([this.message]);

  /// Why, when the user did not choose to sign out.
  final String? message;
}

class SignedIn extends SessionState {
  const SignedIn(this.me, {this.offline = false});

  final Me me;

  /// Started without a connection: [me] is the cached copy.
  final bool offline;
}

const sessionEndedMessage = 'Your session ended. Sign in again.';

class SessionController extends Notifier<SessionState> {
  TokenManager get _tokens => ref.read(tokenManagerProvider);
  SecureStore get _store => ref.read(secureStoreProvider);
  Dio get _dio => ref.read(dioProvider);

  static final _anonymous = Options(extra: {AuthInterceptor.anonymous: true});

  @override
  SessionState build() {
    ref.watch(tokenManagerProvider).onSessionEnded = () => state = const SignedOut(sessionEndedMessage);
    unawaited(Future.microtask(restore));
    return const SessionLoading();
  }

  Future<void> restore() async {
    if (!await _tokens.hasSession) {
      state = const SignedOut();
      return;
    }
    switch (await _tokens.refresh()) {
      case RefreshOutcome.refreshed:
        try {
          await reloadMe();
        } on ApiException {
          if (await _tokens.hasSession) await _useCachedMe(); // otherwise the session just ended
        }
      case RefreshOutcome.unavailable:
        await _useCachedMe();
      case RefreshOutcome.ended:
        state = const SignedOut(sessionEndedMessage);
    }
  }

  Future<void> _useCachedMe() async {
    final cached = await _store.read(StoreKeys.me);
    state = cached == null
        ? const SignedOut('Cannot reach EventFlow. Check your connection and try again.')
        : SignedIn(Me.fromJson(jsonDecode(cached) as Map<String, dynamic>), offline: true);
  }

  Future<void> reloadMe() => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/me');
    final me = Me.fromJson(response.data!);
    await _store.write(StoreKeys.me, jsonEncode(me.toJson()));
    state = SignedIn(me);
  });

  Future<void> signIn(String email, String password) => guard(() async {
    final response = await _dio.post<Map<String, dynamic>>(
      '/api/v1/auth/login',
      data: {'email': email.trim(), 'password': password},
      options: _anonymous,
    );
    await _tokens.clear(); // nothing of an earlier account survives
    await _tokens.save(response.data!);
    await reloadMe();
  });

  /// Ends this session, or every session of the account. Local data is removed even if the API cannot be reached.
  Future<void> signOut({bool everywhere = false}) async {
    try {
      final refresh = await _store.read(StoreKeys.refreshToken);
      await _dio.post<void>(
        everywhere ? '/api/v1/auth/logout-all' : '/api/v1/auth/logout',
        data: everywhere ? null : {'refreshToken': refresh},
      );
    } on DioException {
      // Offline or already ended: the session expires on the server by itself.
    }
    await endLocally();
  }

  /// Clears the device without calling the API (after the server has already ended the session).
  Future<void> endLocally([String? message]) async {
    await _tokens.clear();
    state = SignedOut(message);
  }
}

final sessionProvider = NotifierProvider<SessionController, SessionState>(SessionController.new);

final meProvider = Provider<Me?>((ref) {
  final state = ref.watch(sessionProvider);
  return state is SignedIn ? state.me : null;
});

/// Data providers watch this, so nothing fetched for one account is shown to the next.
final userIdProvider = Provider<String?>((ref) => ref.watch(meProvider.select((me) => me?.id)));
