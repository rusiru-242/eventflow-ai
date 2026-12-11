import 'dart:math' as math;

import 'package:eventflow_mobile/app.dart';
import 'package:eventflow_mobile/core/theme/app_theme.dart';
import 'package:eventflow_mobile/core/theme/app_tokens.dart';
import 'package:eventflow_mobile/features/system/data/ping_repository.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class _OkPingRepository implements PingRepository {
  @override
  Future<PingResult> ping() async => PingResult(status: 'ok', version: '0.1.0', timestampUtc: DateTime.utc(2026));
}

double _contrast(Color a, Color b) {
  final la = a.computeLuminance();
  final lb = b.computeLuminance();
  return (math.max(la, lb) + 0.05) / (math.min(la, lb) + 0.05);
}

void main() {
  for (final (brightness, palette) in [(Brightness.light, AppPalette.light), (Brightness.dark, AppPalette.dark)]) {
    testWidgets('the ping screen uses the ${brightness.name} design tokens', (tester) async {
      tester.platformDispatcher.platformBrightnessTestValue = brightness;
      addTearDown(tester.platformDispatcher.clearPlatformBrightnessTestValue);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [pingRepositoryProvider.overrideWithValue(_OkPingRepository())],
          child: const EventFlowApp(),
        ),
      );
      await tester.pumpAndSettle();

      final context = tester.element(find.byKey(const Key('ping-success')));
      final theme = Theme.of(context);
      expect(theme.brightness, brightness);
      expect(theme.colorScheme.primary, palette.primary);
      expect(theme.colorScheme.surface, palette.background);
      expect(AppPalette.of(context), same(palette));

      final scaffold = tester.widget<Scaffold>(find.byType(Scaffold));
      expect(scaffold.backgroundColor ?? theme.scaffoldBackgroundColor, palette.background);
      final icon = tester.widget<Icon>(find.byKey(const Key('ping-success-icon')));
      expect(icon.color, palette.statusSuccessForeground);
      expect(find.text('API status: ok'), findsOneWidget);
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
