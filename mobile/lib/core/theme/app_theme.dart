import 'package:flutter/material.dart';

import 'app_tokens.dart';

/// Material 3 themes built from the EventFlow design tokens (same colours, type scale and radius as the web).
/// Widgets read the extra roles (success, warning, info, status tones) with `AppPalette.of(context)`.
abstract final class AppTheme {
  /// Bundled (assets/fonts, OFL), the same family as the web.
  static const fontFamily = 'Inter';

  static ThemeData light() => _build(AppPalette.light, Brightness.light);

  static ThemeData dark() => _build(AppPalette.dark, Brightness.dark);

  static ThemeData _build(AppPalette p, Brightness brightness) {
    final scheme = ColorScheme(
      brightness: brightness,
      primary: p.primary,
      onPrimary: p.primaryForeground,
      primaryContainer: p.accent,
      onPrimaryContainer: p.accentForeground,
      secondary: p.secondaryForeground,
      onSecondary: p.secondary,
      secondaryContainer: p.secondary,
      onSecondaryContainer: p.secondaryForeground,
      tertiary: p.statusAiForeground,
      onTertiary: p.statusAi,
      tertiaryContainer: p.statusAi,
      onTertiaryContainer: p.statusAiForeground,
      error: p.destructive,
      onError: p.destructiveForeground,
      errorContainer: p.statusDanger,
      onErrorContainer: p.statusDangerForeground,
      surface: p.background,
      onSurface: p.foreground,
      surfaceContainerLowest: p.background,
      surfaceContainerLow: p.card,
      surfaceContainer: p.card,
      surfaceContainerHigh: p.muted,
      surfaceContainerHighest: p.muted,
      onSurfaceVariant: p.mutedForeground,
      outline: p.input,
      outlineVariant: p.border,
      inverseSurface: p.foreground,
      onInverseSurface: p.background,
      inversePrimary: p.accent,
      shadow: Colors.black,
      scrim: Colors.black,
    );

    final shape = RoundedRectangleBorder(borderRadius: BorderRadius.circular(AppTokens.radiusMd));
    final base = ThemeData(
      colorScheme: scheme,
      useMaterial3: true,
      brightness: brightness,
      fontFamily: fontFamily,
      materialTapTargetSize: MaterialTapTargetSize.padded, // 48 dp targets on every platform
    );

    return base.copyWith(
      scaffoldBackgroundColor: p.background,
      dividerColor: p.border,
      textTheme: _textTheme(base.textTheme, p),
      extensions: [p],
      cardTheme: CardThemeData(
        color: p.card,
        elevation: 0,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(AppTokens.radiusXl),
          side: BorderSide(color: p.border),
        ),
      ),
      filledButtonTheme: FilledButtonThemeData(style: FilledButton.styleFrom(shape: shape)),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          shape: shape,
          side: BorderSide(color: p.input),
        ),
      ),
      textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(shape: shape)),
      inputDecorationTheme: InputDecorationTheme(
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(AppTokens.radiusMd),
          borderSide: BorderSide(color: p.input),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(AppTokens.radiusMd),
          borderSide: BorderSide(color: p.input),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(AppTokens.radiusMd),
          borderSide: BorderSide(color: p.ring, width: 2),
        ),
      ),
      progressIndicatorTheme: ProgressIndicatorThemeData(color: p.primary),
    );
  }

  static TextStyle? _style(TextStyle? base, ({double size, double height}) t, FontWeight weight, Color color) =>
      base?.copyWith(
        fontSize: t.size,
        height: t.height / t.size,
        fontWeight: weight,
        color: color,
        fontVariations: [FontVariation('wght', weight.value.toDouble())], // Inter is a variable font
      );

  static TextTheme _textTheme(TextTheme base, AppPalette p) => base.copyWith(
    displaySmall: _style(base.displaySmall, AppTokens.textDisplay, FontWeight.w700, p.foreground),
    headlineMedium: _style(base.headlineMedium, AppTokens.text3xl, FontWeight.w700, p.foreground),
    headlineSmall: _style(base.headlineSmall, AppTokens.text2xl, FontWeight.w600, p.foreground),
    titleLarge: _style(base.titleLarge, AppTokens.textXl, FontWeight.w600, p.foreground),
    titleMedium: _style(base.titleMedium, AppTokens.textLg, FontWeight.w500, p.foreground),
    bodyLarge: _style(base.bodyLarge, AppTokens.textBase, FontWeight.w400, p.foreground),
    bodyMedium: _style(base.bodyMedium, AppTokens.textSm, FontWeight.w400, p.foreground),
    bodySmall: _style(base.bodySmall, AppTokens.textXs, FontWeight.w400, p.mutedForeground),
    labelLarge: _style(base.labelLarge, AppTokens.textSm, FontWeight.w500, p.foreground),
    labelMedium: _style(base.labelMedium, AppTokens.textXs, FontWeight.w500, p.foreground),
  );
}
