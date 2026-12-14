import 'dart:async';

import 'package:dio/dio.dart';
import 'package:eventflow_mobile/core/auth/secure_store.dart';
import 'package:eventflow_mobile/core/auth/session.dart';
import 'package:eventflow_mobile/core/network/api_client.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import '../../support/fake_api.dart';
import '../../support/fakes.dart';

void main() {
  late FakeApi api;
  late MemoryStore store;
  late ProviderContainer container;

  SessionState session() => container.read(sessionProvider);
  Dio dio() => container.read(dioProvider);
  Future<void> signIn(String role) =>
      container.read(sessionProvider.notifier).signIn('$role@eventflow.test', 'Passw0rd!x');

  setUp(() async {
    api = FakeApi();
    store = MemoryStore();
    container = ProviderContainer(
      overrides: Harness(api: api, store: store).overrides,
    );
    container.listen(sessionProvider, (_, _) {});
    await pumpEventQueue();
  });
  tearDown(() => container.dispose());

  test('signing in keeps the refresh token in secure storage and the access token only in memory', () async {
    await signIn('attendee');
    expect(session(), isA<SignedIn>());
    expect(store.values[StoreKeys.refreshToken], startsWith('refresh-'));
    expect(store.values.values.any((v) => v.contains('access-')), isFalse);
  });

  test('requests that fail together share one refresh, so the rotated token is used once', () async {
    await signIn('attendee');
    api.expireAccessTokens();
    final release = Completer<void>();
    api.holdRefresh = release.future;

    final requests = [for (var i = 0; i < 5; i++) dio().get<dynamic>('/api/v1/me')];
    await pumpEventQueue();
    release.complete();
    final responses = await Future.wait(requests);

    expect(responses.map((r) => r.statusCode), everyElement(200));
    expect(api.count('POST /api/v1/auth/refresh'), 1);
    expect(session(), isA<SignedIn>());
  });

  test('a refused refresh token (reuse, revocation) signs out and clears everything', () async {
    await signIn('attendee');
    store.values[StoreKeys.tickets] = '[]';
    api.revokeSessions();

    await expectLater(dio().get<dynamic>('/api/v1/me'), throwsA(isA<DioException>()));

    expect(session(), isA<SignedOut>().having((s) => s.message, 'message', sessionEndedMessage));
    expect(store.values, isEmpty);
  });

  test('being offline keeps the session', () async {
    await signIn('attendee');
    api.expireAccessTokens();
    api.offline = true;

    await expectLater(dio().get<dynamic>('/api/v1/me'), throwsA(isA<DioException>()));

    expect(session(), isA<SignedIn>());
    expect(store.values[StoreKeys.refreshToken], isNotNull);
  });

  test('starting offline uses the cached account and says so', () async {
    await signIn('organizer');
    api.offline = true;
    final restarted = ProviderContainer(
      overrides: Harness(api: api, store: store).overrides,
    );
    addTearDown(restarted.dispose);
    restarted.listen(sessionProvider, (_, _) {});
    await pumpEventQueue();

    expect(
      restarted.read(sessionProvider),
      isA<SignedIn>().having((s) => s.offline, 'offline', isTrue).having((s) => s.me.id, 'id', 'user-organizer'),
    );
  });

  test('signing out revokes the session and leaves nothing on the phone', () async {
    await signIn('attendee');
    await container.read(sessionProvider.notifier).signOut();

    expect(api.count('POST /api/v1/auth/logout'), 1);
    expect(store.values, isEmpty);
    expect(session(), isA<SignedOut>());
  });
}
