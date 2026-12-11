import 'package:flutter/material.dart';

/// EventFlow AI design tokens for Flutter.
///
/// The colours are the web tokens in `frontend/src/index.css` (OKLCH) converted to sRGB. A frontend unit test
/// (`src/styles/mobile-tokens.test.ts`) recomputes them from the CSS and fails if this file drifts, so change
/// the CSS first and copy the values the test reports.
@immutable
class AppPalette extends ThemeExtension<AppPalette> {
  const AppPalette({
    required this.background,
    required this.foreground,
    required this.card,
    required this.cardForeground,
    required this.primary,
    required this.primaryForeground,
    required this.secondary,
    required this.secondaryForeground,
    required this.muted,
    required this.mutedForeground,
    required this.accent,
    required this.accentForeground,
    required this.destructive,
    required this.destructiveForeground,
    required this.success,
    required this.successForeground,
    required this.warning,
    required this.warningForeground,
    required this.info,
    required this.infoForeground,
    required this.border,
    required this.input,
    required this.ring,
    required this.statusNeutral,
    required this.statusNeutralForeground,
    required this.statusInfo,
    required this.statusInfoForeground,
    required this.statusProgress,
    required this.statusProgressForeground,
    required this.statusAi,
    required this.statusAiForeground,
    required this.statusSuccess,
    required this.statusSuccessForeground,
    required this.statusWarning,
    required this.statusWarningForeground,
    required this.statusDanger,
    required this.statusDangerForeground,
  });

  final Color background;
  final Color foreground;
  final Color card;
  final Color cardForeground;
  final Color primary;
  final Color primaryForeground;
  final Color secondary;
  final Color secondaryForeground;
  final Color muted;
  final Color mutedForeground;
  final Color accent;
  final Color accentForeground;
  final Color destructive;
  final Color destructiveForeground;
  final Color success;
  final Color successForeground;
  final Color warning;
  final Color warningForeground;
  final Color info;
  final Color infoForeground;
  final Color border;
  final Color input;
  final Color ring;
  final Color statusNeutral;
  final Color statusNeutralForeground;
  final Color statusInfo;
  final Color statusInfoForeground;
  final Color statusProgress;
  final Color statusProgressForeground;
  final Color statusAi;
  final Color statusAiForeground;
  final Color statusSuccess;
  final Color statusSuccessForeground;
  final Color statusWarning;
  final Color statusWarningForeground;
  final Color statusDanger;
  final Color statusDangerForeground;

  static const AppPalette light = AppPalette(
    background: Color(0xFFFFFFFF),
    foreground: Color(0xFF0F172B),
    card: Color(0xFFFFFFFF),
    cardForeground: Color(0xFF0F172B),
    primary: Color(0xFF4F39F6),
    primaryForeground: Color(0xFFFFFFFF),
    secondary: Color(0xFFF1F5F9),
    secondaryForeground: Color(0xFF1D293D),
    muted: Color(0xFFF1F5F9),
    mutedForeground: Color(0xFF45556C),
    accent: Color(0xFFEEF2FF),
    accentForeground: Color(0xFF372AAC),
    destructive: Color(0xFFC10007),
    destructiveForeground: Color(0xFFFFFFFF),
    success: Color(0xFF016630),
    successForeground: Color(0xFFFFFFFF),
    warning: Color(0xFFFE9A00),
    warningForeground: Color(0xFF461901),
    info: Color(0xFF0069A8),
    infoForeground: Color(0xFFFFFFFF),
    border: Color(0xFFE2E8F0),
    input: Color(0xFFCAD5E2),
    ring: Color(0xFF615FFF),
    statusNeutral: Color(0xFFE2E8F0),
    statusNeutralForeground: Color(0xFF1D293D),
    statusInfo: Color(0xFFDFF2FE),
    statusInfoForeground: Color(0xFF024A70),
    statusProgress: Color(0xFFE0E7FF),
    statusProgressForeground: Color(0xFF372AAC),
    statusAi: Color(0xFFEDE9FE),
    statusAiForeground: Color(0xFF5D0EC0),
    statusSuccess: Color(0xFFDCFCE7),
    statusSuccessForeground: Color(0xFF0D542B),
    statusWarning: Color(0xFFFEF3C6),
    statusWarningForeground: Color(0xFF7B3306),
    statusDanger: Color(0xFFFFE2E2),
    statusDangerForeground: Color(0xFF9F0712),
  );

  static const AppPalette dark = AppPalette(
    background: Color(0xFF020618),
    foreground: Color(0xFFF8FAFC),
    card: Color(0xFF0F172B),
    cardForeground: Color(0xFFF8FAFC),
    primary: Color(0xFF7C86FF),
    primaryForeground: Color(0xFF020618),
    secondary: Color(0xFF1D293D),
    secondaryForeground: Color(0xFFF8FAFC),
    muted: Color(0xFF1D293D),
    mutedForeground: Color(0xFFA6B5CA),
    accent: Color(0xFF1D293D),
    accentForeground: Color(0xFFC6D2FF),
    destructive: Color(0xFFFF6467),
    destructiveForeground: Color(0xFF020618),
    success: Color(0xFF05DF72),
    successForeground: Color(0xFF020618),
    warning: Color(0xFFFFB900),
    warningForeground: Color(0xFF020618),
    info: Color(0xFF00BCFF),
    infoForeground: Color(0xFF020618),
    border: Color(0xFF1D293D),
    input: Color(0xFF314158),
    ring: Color(0xFF7C86FF),
    statusNeutral: Color(0xFF1D293D),
    statusNeutralForeground: Color(0xFFE2E8F0),
    statusInfo: Color(0xFF052F4A),
    statusInfoForeground: Color(0xFFBEDBFF),
    statusProgress: Color(0xFF1E1A4D),
    statusProgressForeground: Color(0xFFC6D2FF),
    statusAi: Color(0xFF2F0D68),
    statusAiForeground: Color(0xFFDDD6FF),
    statusSuccess: Color(0xFF032E15),
    statusSuccessForeground: Color(0xFFA4F4CF),
    statusWarning: Color(0xFF461901),
    statusWarningForeground: Color(0xFFFEE685),
    statusDanger: Color(0xFF460809),
    statusDangerForeground: Color(0xFFFFC9C9),
  );

  /// The palette of the current theme.
  static AppPalette of(BuildContext context) => Theme.of(context).extension<AppPalette>() ?? light;

  @override
  AppPalette copyWith() => this;

  /// Palettes switch with the theme; there is no in-between palette worth interpolating.
  @override
  AppPalette lerp(AppPalette? other, double t) => t < 0.5 || other == null ? this : other;
}

/// Radius, spacing and type scale shared with the web app (1rem = 16 logical pixels).
abstract final class AppTokens {
  /// `--radius` (0.625rem) and the derived sm/md/lg/xl radii.
  static const double radius = 10;
  static const double radiusSm = 6;
  static const double radiusMd = 8;
  static const double radiusLg = radius;
  static const double radiusXl = 14;

  /// `--spacing` (0.25rem): multiply like Tailwind's spacing scale.
  static const double spacing = 4;

  /// Font size → line height in logical pixels, as `--text-*` and `--text-*--line-height`.
  static const ({double size, double height}) textXs = (size: 12, height: 16);
  static const ({double size, double height}) textSm = (size: 14, height: 20);
  static const ({double size, double height}) textBase = (size: 16, height: 24);
  static const ({double size, double height}) textLg = (size: 18, height: 28);
  static const ({double size, double height}) textXl = (size: 20, height: 28);
  static const ({double size, double height}) text2xl = (size: 24, height: 32);
  static const ({double size, double height}) text3xl = (size: 30, height: 36);
  static const ({double size, double height}) textDisplay = (size: 48, height: 52.8);
}
