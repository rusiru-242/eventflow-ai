import 'dart:async';

import 'package:eventflow_mobile/app.dart';
import 'package:eventflow_mobile/core/network/api_exception.dart';
import 'package:eventflow_mobile/features/system/data/ping_repository.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class _FakePingRepository implements PingRepository {
  _FakePingRepository(this._future);

  final Future<PingResult> Function() _future;

  @override
  Future<PingResult> ping() => _future();
}

Widget _app(PingRepository repository) =>
    ProviderScope(overrides: [pingRepositoryProvider.overrideWithValue(repository)], child: const EventFlowApp());

void main() {
  testWidgets('shows loading, then the ping result on success', (tester) async {
    final completer = Completer<PingResult>();
    await tester.pumpWidget(_app(_FakePingRepository(() => completer.future)));

    expect(find.text('EventFlow AI'), findsOneWidget);
    expect(find.byKey(const Key('ping-loading')), findsOneWidget);

    completer.complete(PingResult(status: 'ok', version: '0.1.0', timestampUtc: DateTime.utc(2026)));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('ping-success')), findsOneWidget);
    expect(find.text('API status: ok'), findsOneWidget);
  });

  testWidgets('shows an error state with retry when the API is unreachable', (tester) async {
    await tester.pumpWidget(
      _app(_FakePingRepository(() async => throw const ApiException('Unable to reach the EventFlow API.'))),
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('ping-error')), findsOneWidget);
    expect(find.textContaining('Unable to reach the EventFlow API.'), findsOneWidget);
    expect(find.text('Retry'), findsOneWidget);
  });
}
