import 'dart:math' as math;

import 'package:eventflow_mobile/core/theme/app_theme.dart';
import 'package:eventflow_mobile/core/theme/app_tokens.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../../support/fakes.dart';
import '../../support/pump.dart';

double _contrast(Color a, Color b) {
  final la = a.computeLuminance();
  final lb = b.computeLuminance();
  return (math.max(la, lb) + 0.05) / (math.min(la, lb) + 0.05);
}

void main() {
  for (final (brightness, palette) in [(Brightness.light, AppPalette.light), (Brightness.dark, AppPalette.dark)]) {
    testWidgets('the app uses the ${brightness.name} design tokens', (tester) async {
      tester.platformDispatcher.platformBrightnessTestValue = brightness;
      addTearDown(tester.platformDispatcher.clearPlatformBrightnessTestValue);

      await tester.pumpWidget(Harness().app());
      await settle(tester);

      final theme = Theme.of(tester.element(find.text('Sign in to EventFlow')));
      expect(theme.brightness, brightness);
      expect(theme.colorScheme.primary, palette.primary);
      expect(theme.colorScheme.surface, palette.background);
      expect(theme.textTheme.bodyMedium?.fontFamily, 'Inter');
      await closeApp(tester);
    });
  }

  test('text colours meet WCAG AA (4.5:1) in both palettes', () {
    for (final p in [AppPalette.light, AppPalette.dark]) {
      final pairs = <(Color, Color)>[
        (p.foreground, p.background),
        (p.cardForeground, p.card),
        (p.mutedForeground, p.background),
        (p.mutedForeground, p.muted),
        (p.primaryForeground, p.primary),
        (p.accentForeground, p.accent),
        (p.destructiveForeground, p.destructive),
        (p.statusSuccessForeground, p.statusSuccess),
        (p.statusWarningForeground, p.statusWarning),
        (p.statusDangerForeground, p.statusDanger),
        (p.statusInfoForeground, p.statusInfo),
        (p.statusAiForeground, p.statusAi),
        (p.statusProgressForeground, p.statusProgress),
        (p.statusNeutralForeground, p.statusNeutral),
      ];
      for (final (fg, bg) in pairs) {
        expect(_contrast(fg, bg), greaterThanOrEqualTo(4.5), reason: '$fg on $bg');
      }
    }
  });

  test('the themes share the web radius and type scale', () {
    final light = AppTheme.light();
    expect(light.textTheme.bodyMedium?.fontSize, 14);
    expect(light.textTheme.bodyMedium?.height, 20 / 14);
    expect(light.textTheme.headlineMedium?.fontSize, 30);
    final shape = light.cardTheme.shape! as RoundedRectangleBorder;
    expect(shape.borderRadius, BorderRadius.circular(AppTokens.radiusXl));
  });
}
