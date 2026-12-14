import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

/// Helpers for tests on a real device, where requests take real time.
Future<void> waitFor(WidgetTester tester, Finder finder, {Duration timeout = const Duration(seconds: 30)}) async {
  final end = DateTime.now().add(timeout);
  while (finder.evaluate().isEmpty) {
    if (DateTime.now().isAfter(end)) fail('Timed out waiting for $finder');
    await tester.pump(const Duration(milliseconds: 100));
  }
  await pause(tester);
}

Future<void> pause(WidgetTester tester, [int milliseconds = 600]) async {
  for (var i = 0; i < milliseconds ~/ 100; i++) {
    await tester.pump(const Duration(milliseconds: 100));
  }
}

/// Waits for [text], scrolling the page down to it if needed, then taps it.
Future<void> tapText(WidgetTester tester, String text) async {
  await reveal(tester, find.text(text));
  await tester.tap(find.text(text).last);
  await pause(tester);
}

/// Brings [finder] on screen. Lists build their rows lazily, so scroll until it exists.
Future<void> reveal(WidgetTester tester, Finder finder) async {
  final end = DateTime.now().add(const Duration(seconds: 30));
  while (finder.evaluate().isEmpty) {
    if (DateTime.now().isAfter(end)) fail('Timed out waiting for $finder');
    final lists = find.byWidgetPredicate((w) => w is Scrollable && w.axisDirection == AxisDirection.down);
    if (lists.evaluate().isNotEmpty) await tester.drag(lists.last, const Offset(0, -200));
    await tester.pump(const Duration(milliseconds: 200));
  }
  await tester.ensureVisible(finder.last);
  await pause(tester);
}

/// Drags the page back to its beginning.
Future<void> scrollToTop(WidgetTester tester) async {
  final lists = find.byWidgetPredicate((w) => w is Scrollable && w.axisDirection == AxisDirection.down);
  for (var i = 0; i < 6; i++) {
    await tester.drag(lists.last, const Offset(0, 600));
    await tester.pump(const Duration(milliseconds: 200));
  }
  await pause(tester);
}

Future<void> signIn(WidgetTester tester, String email, String password) async {
  await waitFor(tester, find.widgetWithText(TextFormField, 'E-mail'));
  await tester.enterText(find.widgetWithText(TextFormField, 'E-mail'), email);
  await tester.enterText(find.widgetWithText(TextFormField, 'Password'), password);
  FocusManager.instance.primaryFocus?.unfocus();
  await pause(tester);
  await tapText(tester, 'Sign in');
  await waitFor(tester, find.byType(NavigationBar));
}

Future<void> signOut(WidgetTester tester) async {
  await tester.tap(find.byTooltip('Account'));
  await pause(tester);
  await tapText(tester, 'Sign out');
  await waitFor(tester, find.text('Sign in to EventFlow'));
}

Future<void> tab(WidgetTester tester, String label) async {
  await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)));
  await pause(tester);
}

Future<void> back(WidgetTester tester) async {
  await tester.tap(find.byType(BackButton).last);
  await pause(tester);
}
