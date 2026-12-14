import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import 'fakes.dart';

/// Lets requests, redirects and animations finish. `pumpAndSettle` cannot be used: progress indicators never settle.
Future<void> settle(WidgetTester tester) async {
  for (var i = 0; i < 12; i++) {
    await tester.pump(const Duration(milliseconds: 80));
  }
}

/// A phone-sized screen.
void usePhone(WidgetTester tester, {double textScale = 1}) {
  tester.view.physicalSize = const Size(1080, 2340);
  tester.view.devicePixelRatio = 3;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(tester.view.reset);
  addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
}

Future<void> signIn(WidgetTester tester, String role) async {
  await tester.enterText(find.widgetWithText(TextFormField, 'E-mail'), '$role@eventflow.test');
  await tester.enterText(find.widgetWithText(TextFormField, 'Password'), 'Passw0rd!x');
  final button = find.widgetWithText(FilledButton, 'Sign in');
  await tester.ensureVisible(button);
  await tester.pump();
  await tester.tap(button);
  await settle(tester);
}

/// Unmounts the app so that its timers (hub ping and reconnect) are cancelled.
Future<void> closeApp(WidgetTester tester) async {
  await tester.pumpWidget(const SizedBox());
  await tester.pump(const Duration(seconds: 1));
}

/// Starts the app and signs in as [role].
Future<Harness> startAs(
  WidgetTester tester,
  String role, {
  Harness? harness,
  ThemeMode themeMode = ThemeMode.system,
}) async {
  final h = harness ?? Harness();
  await tester.pumpWidget(h.app(themeMode: themeMode));
  await settle(tester);
  await signIn(tester, role);
  return h;
}
