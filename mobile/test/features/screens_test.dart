import 'dart:async';

import 'package:eventflow_mobile/features/organizer/scan_source.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:qr_flutter/qr_flutter.dart';

import '../support/fake_api.dart';
import '../support/fakes.dart';
import '../support/pump.dart';

Future<void> _tab(WidgetTester tester, String label) async {
  await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)));
  await settle(tester);
}

Future<void> _tapText(WidgetTester tester, String text) async {
  await tester.ensureVisible(find.text(text).last);
  await settle(tester);
  await tester.tap(find.text(text).last);
  await settle(tester);
}

Future<void> _back(WidgetTester tester) async {
  await tester.tap(find.byType(BackButton));
  await settle(tester);
}

/// Scrolls the page until [text] is built and on screen.
Future<void> _scrollTo(WidgetTester tester, String text, {double step = 200}) async {
  for (var i = 0; i < 60 && find.text(text).evaluate().isEmpty; i++) {
    await tester.drag(find.byType(Scrollable).first, Offset(0, -step));
    await tester.pump(const Duration(milliseconds: 50));
  }
  await tester.ensureVisible(find.text(text).last);
  await settle(tester);
}

void main() {
  testWidgets('discover shows loading, then results, then an empty search', (tester) async {
    usePhone(tester);
    final gate = Completer<void>();
    final h = Harness();
    h.api.overrides['GET /api/v1/events/public'] = (_) async {
      await gate.future;
      return ok({'items': <Object>[], 'page': 1, 'totalPages': 0, 'totalCount': 0});
    };
    await startAs(tester, 'attendee', harness: h);
    expect(find.byType(CircularProgressIndicator), findsOneWidget);

    gate.complete();
    await settle(tester);
    expect(find.text('No events found'), findsOneWidget);
    await closeApp(tester);
  });

  testWidgets('an error offers a retry', (tester) async {
    usePhone(tester);
    final h = Harness();
    h.api.overrides['GET /api/v1/events/public'] = (_) => problem(500, 'server-error', 'boom');
    await startAs(tester, 'attendee', harness: h);
    expect(find.text('Something went wrong'), findsOneWidget);

    h.api.overrides.clear();
    await _tapText(tester, 'Retry');
    expect(find.text('Colombo Tech Summit'), findsOneWidget);
    await closeApp(tester);
  });

  testWidgets('a wrong password is explained', (tester) async {
    usePhone(tester);
    final h = Harness();
    await tester.pumpWidget(h.app());
    await settle(tester);
    await tester.enterText(find.widgetWithText(TextFormField, 'E-mail'), 'attendee@eventflow.test');
    await tester.enterText(find.widgetWithText(TextFormField, 'Password'), 'wrong');
    await tester.tap(find.widgetWithText(FilledButton, 'Sign in'));
    await settle(tester);

    expect(find.text('Wrong e-mail or password.'), findsOneWidget);
    await closeApp(tester);
  });

  testWidgets('the ticket screen shows the QR code and raises the brightness', (tester) async {
    usePhone(tester);
    final h = Harness()..api.registered = true;
    await startAs(tester, 'attendee', harness: h);
    await _tab(tester, 'Tickets');
    await _tapText(tester, 'Colombo Tech Summit');

    expect(find.byType(QrImageView), findsOneWidget);
    expect(h.brightness.boosts, 1);
    await _back(tester);
    expect(h.brightness.restores, 1);
    await closeApp(tester);
  });

  testWidgets('the tickets screen has an empty state', (tester) async {
    usePhone(tester);
    await startAs(tester, 'attendee');
    await _tab(tester, 'Tickets');
    expect(find.text('No tickets yet'), findsOneWidget);
    await closeApp(tester);
  });

  testWidgets('the app switcher shows a cover instead of the content', (tester) async {
    usePhone(tester);
    await startAs(tester, 'attendee');
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    await tester.pump();
    expect(find.byKey(const Key('privacy-cover')), findsOneWidget);
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await settle(tester);
    expect(find.byKey(const Key('privacy-cover')), findsNothing);
    await closeApp(tester);
  });

  testWidgets('the scanner reports success, duplicate and invalid codes', (tester) async {
    usePhone(tester);
    final h = await startAs(tester, 'organizer');
    await _tapText(tester, 'Colombo Tech Summit');
    await _tapText(tester, 'Check in tickets');

    Future<void> scan(String code, String expected) async {
      h.scanner.scan(code);
      await settle(tester);
      expect(find.text(expected), findsOneWidget);
    }

    await scan('EF1.$ticketId.x', 'Checked in');
    // Still in front of the camera: ignored until "Scan next".
    h.scanner.scan('EF1.$ticketId.x');
    await settle(tester);
    expect(h.api.count('POST /api/v1/checkins/scan'), 1);

    await _tapText(tester, 'Scan next');
    await scan('EF1.$ticketId.x', 'Already checked in');
    await _tapText(tester, 'Scan next');
    await scan('https://example.com', 'Not a valid ticket');
    await _tapText(tester, 'Scan next');
    h.api.offline = true;
    await scan('EF1.$ticketId.x', 'Could not check the ticket');
    await closeApp(tester);
  });

  testWidgets('a refused camera permission leads to the settings', (tester) async {
    await tester.pumpWidget(const MaterialApp(home: Scaffold(body: CameraPermissionDenied())));
    expect(find.text('Camera access is off'), findsOneWidget);
    expect(find.text('Open settings'), findsOneWidget);
  });

  testWidgets('rejecting needs a comment before anything is sent', (tester) async {
    usePhone(tester);
    final h = await startAs(tester, 'approver');
    await _tapText(tester, 'Colombo Tech Summit');
    await _scrollTo(tester, 'Reject');
    expect(find.text('Override'), findsNothing);
    await _tapText(tester, 'Reject');

    await _tapText(tester, 'Confirm');
    expect(find.text('Say why, so the organizer can act on it.'), findsOneWidget);
    expect(h.api.count('POST /api/v1/approvals/$approvalId/decisions'), 0);

    await tester.enterText(find.widgetWithText(TextFormField, 'Comment'), 'Over budget');
    await _tapText(tester, 'Confirm');
    expect(h.api.bodies['POST /api/v1/approvals/$approvalId/decisions'], {
      'decision': 'Reject',
      'comment': 'Over budget',
      'override': false,
    });
    expect(h.api.approvalStatus, 'Rejected');
    await closeApp(tester);
  });

  testWidgets('an override warns and requires a reason', (tester) async {
    usePhone(tester);
    final h = await startAs(tester, 'admin');
    await _tapText(tester, 'Colombo Tech Summit');
    await _scrollTo(tester, 'Override');
    await _tapText(tester, 'Override');

    expect(find.textContaining('without the required approvals'), findsOneWidget);
    await tester.tap(find.widgetWithText(FilledButton, 'Override'));
    await settle(tester);
    expect(find.text('An override needs a reason.'), findsOneWidget);
    expect(h.api.count('POST /api/v1/approvals/$approvalId/decisions'), 0);
    await closeApp(tester);
  });

  testWidgets('a refused decision stays in the dialog with the reason', (tester) async {
    usePhone(tester);
    final h = await startAs(tester, 'approver');
    h.api.overrides['POST /api/v1/approvals/$approvalId/decisions'] = (_) =>
        problem(403, 'own-request', 'You cannot decide your own request.');
    await _tapText(tester, 'Colombo Tech Summit');
    await _scrollTo(tester, 'Approve');
    await _tapText(tester, 'Approve');
    await _tapText(tester, 'Confirm');

    expect(find.text('You cannot decide your own request.'), findsOneWidget);
    await closeApp(tester);
  });

  testWidgets('alerts can be marked read', (tester) async {
    usePhone(tester);
    final h = Harness()..api.addNotification('Approval requested', link: '/admin/approvals');
    await startAs(tester, 'approver', harness: h);
    await _tab(tester, 'Alerts');
    expect(find.text('Approval requested'), findsOneWidget);

    await _tapText(tester, 'Mark all read');
    expect(h.api.unread, 0);
    await closeApp(tester);
  });

  // Every screen at 2.0 text scale, in both themes: a layout overflow fails the test.
  for (final mode in [ThemeMode.light, ThemeMode.dark]) {
    testWidgets('signed-out screens fit at 2.0 text scale (${mode.name})', (tester) async {
      usePhone(tester, textScale: 2);
      await tester.pumpWidget(Harness().app(themeMode: mode));
      await settle(tester);
      await _tapText(tester, 'Forgot your password?');
      await _tapText(tester, 'I have a reset link');
      await _back(tester);
      await _back(tester);
      await _tapText(tester, 'Create an attendee account');
      await closeApp(tester);
    });

    testWidgets('attendee screens fit at 2.0 text scale (${mode.name})', (tester) async {
      usePhone(tester, textScale: 2);
      final h = Harness()..api.registered = true;
      h.api.addNotification('You are registered');
      await startAs(tester, 'attendee', harness: h, themeMode: mode);
      await _tapText(tester, 'Colombo Tech Summit');
      await _scrollTo(tester, 'Cancel registration');
      await _back(tester);
      await _tab(tester, 'Tickets');
      await _tapText(tester, 'Colombo Tech Summit');
      await _back(tester);
      await _tab(tester, 'Alerts');
      for (final page in ['Notification preferences', 'Sessions and devices']) {
        await tester.tap(find.byTooltip('Account'));
        await settle(tester);
        await _scrollTo(tester, page);
        await _tapText(tester, page);
        await _back(tester);
        await _back(tester);
      }
      await tester.tap(find.byTooltip('Account'));
      await settle(tester);
      await _scrollTo(tester, 'Change password');
      await _tapText(tester, 'Change password');
      await _tapText(tester, 'Cancel');
      await closeApp(tester);
    });

    testWidgets('organizer screens fit at 2.0 text scale (${mode.name})', (tester) async {
      usePhone(tester, textScale: 2);
      final h = await startAs(tester, 'organizer', themeMode: mode);
      await _tapText(tester, 'Colombo Tech Summit');
      await _scrollTo(tester, 'Registrations');
      await _tapText(tester, 'Registrations');
      await _back(tester);
      await _scrollTo(tester, 'Schedule');
      await _scrollTo(tester, 'Check in tickets', step: -200);
      await _tapText(tester, 'Check in tickets');
      h.scanner.scan('nonsense');
      await settle(tester);
      expect(find.text('Not a valid ticket'), findsOneWidget);
      await closeApp(tester);
    });

    testWidgets('approver screens fit at 2.0 text scale (${mode.name})', (tester) async {
      usePhone(tester, textScale: 2);
      await startAs(tester, 'admin', themeMode: mode);
      await _tab(tester, 'Approvals');
      await _tapText(tester, 'Colombo Tech Summit');
      await _scrollTo(tester, 'Override');
      await _tapText(tester, 'Override');
      await closeApp(tester);
    });
  }
}
