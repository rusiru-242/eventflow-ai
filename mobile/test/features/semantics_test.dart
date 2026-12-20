import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter_test/flutter_test.dart';

import '../support/fakes.dart';
import '../support/pump.dart';

/// What a screen reader (TalkBack, VoiceOver) is given. Walks the semantics tree of the current screen and fails when a
/// control a person can activate has nothing to announce, or when the screen has no heading to land on.
/// It asserts the semantics the app exposes; it does not replace trying TalkBack on a device (docs/QA_MANUAL_CHECKLIST.md).
List<String> _unlabeledControls(WidgetTester tester) {
  final problems = <String>[];
  void visit(SemanticsNode node) {
    final data = node.getSemanticsData();
    final hidden = data.flagsCollection.isHidden;
    final activatable =
        data.flagsCollection.isButton ||
        data.hasAction(SemanticsAction.tap) ||
        data.hasAction(SemanticsAction.longPress);
    final announces = data.label.trim().isNotEmpty || data.value.trim().isNotEmpty || data.tooltip.trim().isNotEmpty;
    // The barrier behind a dialog is tappable by design and announced by the dialog itself.
    final barrier =
        data.hasAction(SemanticsAction.tap) &&
        !data.flagsCollection.isButton &&
        data.label.isEmpty &&
        node.rect.size.longestSide > 900;
    if (!hidden && activatable && !announces && !barrier) {
      problems.add('unlabeled control at ${node.rect} flags=${data.flagsCollection}');
    }
    node.visitChildren((child) {
      visit(child);
      return true;
    });
  }

  final root = RendererBinding.instance.renderViews.first.owner?.semanticsOwner?.rootSemanticsNode;
  if (root != null) visit(root);
  return problems;
}

bool _hasHeading(WidgetTester tester) {
  var found = false;
  void visit(SemanticsNode node) {
    if (node.getSemanticsData().flagsCollection.isHeader) found = true;
    node.visitChildren((child) {
      visit(child);
      return true;
    });
  }

  final root = RendererBinding.instance.renderViews.first.owner?.semanticsOwner?.rootSemanticsNode;
  if (root != null) visit(root);
  return found;
}

void main() {
  for (final scale in [1.0, 2.0]) {
    testWidgets('sign-in announces its controls and has a heading (text scale $scale)', (tester) async {
      final semantics = tester.ensureSemantics();
      usePhone(tester, textScale: scale);
      await tester.pumpWidget(Harness().app());
      await settle(tester);

      expect(_unlabeledControls(tester), isEmpty);
      expect(_hasHeading(tester), isTrue, reason: 'a screen reader needs a heading to land on');
      expect(find.bySemanticsLabel('E-mail'), findsWidgets);
      expect(find.bySemanticsLabel('Password'), findsWidgets);
      expect(
        tester.getSemantics(find.widgetWithText(FilledButton, 'Sign in')),
        matchesSemantics(
          label: 'Sign in',
          isButton: true,
          hasEnabledState: true,
          isEnabled: true,
          isFocusable: true,
          hasTapAction: true,
          hasFocusAction: true,
        ),
      );
      await closeApp(tester);
      semantics.dispose();
    });

    for (final role in ['attendee', 'organizer', 'approver']) {
      testWidgets('the $role home screen has no unlabeled control (text scale $scale)', (tester) async {
        final semantics = tester.ensureSemantics();
        usePhone(tester, textScale: scale);
        final h = Harness()..api.registered = true;
        h.api.addNotification('You are registered');
        await startAs(tester, role, harness: h);

        expect(
          _unlabeledControls(tester),
          isEmpty,
          reason: 'every button, tab and icon button must announce its purpose',
        );
        expect(_hasHeading(tester), isTrue);
        await closeApp(tester);
        semantics.dispose();
      });
    }
  }

  testWidgets('the account and alerts icons have names a screen reader can say', (tester) async {
    final semantics = tester.ensureSemantics();
    usePhone(tester);
    await startAs(tester, 'attendee');

    expect(find.byTooltip('Account'), findsOneWidget);
    final data = tester.getSemantics(find.byTooltip('Account')).getSemanticsData();
    expect('${data.label} ${data.tooltip}', contains('Account'));
    await closeApp(tester);
    semantics.dispose();
  });
}
