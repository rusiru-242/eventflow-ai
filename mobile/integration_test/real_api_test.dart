import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:eventflow_mobile/app.dart';
import 'package:eventflow_mobile/core/auth/secure_store.dart';
import 'package:eventflow_mobile/core/env/env.dart';
import 'package:eventflow_mobile/features/organizer/scan_source.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:qr_flutter/qr_flutter.dart';

import '../test/support/fakes.dart' show FakeScanner;
import 'device.dart';

/// The three roles end to end against a real API with the demo seed (never production data). Only the camera is
/// replaced. See mobile/README.md; skipped unless E2E_PASSWORD is given.
const _password = String.fromEnvironment('E2E_PASSWORD');
const _event = 'Music Evening (demo)';

/// A second client, standing in for the web app.
Future<Dio> _webClient(String email) async {
  final dio = Dio(BaseOptions(baseUrl: Env.apiBaseUrl, headers: {'X-Client': 'mobile'}));
  final login = await dio.post<Map<String, dynamic>>(
    '/api/v1/auth/login',
    data: {'email': email, 'password': _password},
  );
  dio.options.headers['Authorization'] = 'Bearer ${login.data!['accessToken']}';
  return dio;
}

void main() {
  final binding = IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  testWidgets('attendee, organizer and approver against the real API', skip: _password.isEmpty, (tester) async {
    const store = PlatformSecureStore();
    await store.clear();
    final scanner = FakeScanner();
    await binding.convertFlutterSurfaceToImage();

    Future<void> shot(String name) async {
      FocusManager.instance.primaryFocus?.unfocus();
      await pause(tester, 1000);
      await binding.takeScreenshot(name);
    }

    Future<void> shotBothThemes(String name) async {
      await shot('$name-light');
      tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
      await shot('$name-dark');
      tester.platformDispatcher.platformBrightnessTestValue = Brightness.light;
      await pause(tester);
    }

    tester.platformDispatcher.platformBrightnessTestValue = Brightness.light;
    await tester.pumpWidget(
      ProviderScope(
        retry: (_, _) => null,
        overrides: [scanSourceProvider.overrideWithValue(scanner.build)],
        child: const EventFlowApp(),
      ),
    );
    await waitFor(tester, find.text('Sign in to EventFlow'));
    await shot('01-sign-in-light');

    // Attendee: a change made elsewhere arrives live, then register and open the ticket.
    await signIn(tester, 'attendee@eventflow.test', _password);
    await tab(tester, 'Alerts');
    final web = await _webClient('attendee@eventflow.test');
    final mine = await web.get<Map<String, dynamic>>('/api/v1/me/registrations', queryParameters: {'pageSize': 100});
    final existing = (mine.data!['items'] as List).cast<Map<String, dynamic>>().where(
      (r) => (r['event'] as Map<String, dynamic>)['title'] == _event && r['status'] == 'Registered',
    );
    expect(existing, isNotEmpty, reason: 'Run against a freshly seeded database.');
    expect(find.textContaining('Registration cancelled: $_event'), findsNothing);
    await web.delete<void>('/api/v1/registrations/${existing.first['id']}');
    // No refresh here: the hub delivers it.
    await waitFor(tester, find.textContaining('Registration cancelled: $_event'), timeout: const Duration(seconds: 60));
    await shot('02-attendee-live-notification-light');

    await tab(tester, 'Discover');
    await waitFor(tester, find.text(_event));
    await shotBothThemes('03-attendee-discover');
    await tapText(tester, _event);
    await tapText(tester, 'Register');
    await waitFor(tester, find.text('You are registered'));
    await shot('04-attendee-event-registered-light');
    await tapText(tester, 'Show ticket');
    await waitFor(tester, find.byType(QrImageView));
    await shotBothThemes('05-attendee-ticket');
    final saved = (jsonDecode((await store.read(StoreKeys.tickets))!) as List).cast<Map<String, dynamic>>();
    final payload = saved.firstWhere((t) => t['eventTitle'] == _event && t['status'] == 'Valid')['qrPayload'] as String;
    await back(tester);
    await back(tester);
    await signOut(tester);
    expect(await store.read(StoreKeys.refreshToken), isNull);
    expect(await store.read(StoreKeys.tickets), isNull);

    // Organizer: check the same ticket in.
    await signIn(tester, 'organizer@eventflow.test', _password);
    await tapText(tester, _event);
    await waitFor(tester, find.text('Check in tickets'));
    await shotBothThemes('06-organizer-overview');
    await tapText(tester, 'Check in tickets');
    await waitFor(tester, find.text('Fake camera'));
    scanner.scan(payload);
    await waitFor(tester, find.text('Checked in'));
    await shot('07-organizer-checked-in-light');
    await tapText(tester, 'Scan next');
    scanner.scan(payload);
    await waitFor(tester, find.text('Already checked in'));
    await shot('08-organizer-duplicate-light');
    await back(tester);
    await back(tester);
    await signOut(tester);

    // Approver: the second approval of the conference.
    await signIn(tester, 'approver2@eventflow.test', _password);
    await waitFor(tester, find.text('Annual Conference (demo)'));
    await shot('09-approver-inbox-light');
    await tapText(tester, 'Annual Conference (demo)');
    await waitFor(tester, find.textContaining('1 of 2 approvals'));
    await shotBothThemes('10-approver-detail');
    await tapText(tester, 'Approve');
    await tapText(tester, 'Confirm');
    await waitFor(tester, find.text('Decision recorded.'));
    // The count is at the top of the page, and the list only builds what is near the screen.
    await scrollToTop(tester);
    await waitFor(tester, find.textContaining('2 of 2 approvals'));
    await shot('11-approver-approved-light');
    await back(tester);
    await signOut(tester);

    // The organizer hears about the decision.
    await signIn(tester, 'organizer@eventflow.test', _password);
    await tab(tester, 'Alerts');
    await waitFor(tester, find.textContaining('Annual Conference'));
    await shot('12-organizer-alerts-light');
    await signOut(tester);

    await tester.pumpWidget(const SizedBox());
    await pause(tester, 1000);
  });
}
