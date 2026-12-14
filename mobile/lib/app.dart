import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'core/env/env.dart';
import 'core/platform/privacy_shield.dart';
import 'core/router/app_router.dart';
import 'core/theme/app_theme.dart';
import 'features/notifications/live_updates.dart';
import 'features/push/push.dart';

class EventFlowApp extends ConsumerWidget {
  const EventFlowApp({super.key, this.themeMode = ThemeMode.system});

  final ThemeMode themeMode;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return MaterialApp.router(
      title: 'EventFlow AI',
      theme: AppTheme.light(),
      darkTheme: AppTheme.dark(),
      themeMode: themeMode,
      routerConfig: ref.watch(appRouterProvider),
      debugShowCheckedModeBanner: false,
      builder: (context, child) => PrivacyShield(
        child: PushRegistrar(child: LiveUpdates(child: child!)),
      ),
    );
  }
}

/// Shown instead of the app when it was built with an unusable API address.
class ConfigErrorApp extends StatelessWidget {
  const ConfigErrorApp({super.key, this.url = Env.apiBaseUrl});

  final String url;

  @override
  Widget build(BuildContext context) => MaterialApp(
    theme: AppTheme.light(),
    darkTheme: AppTheme.dark(),
    home: Scaffold(
      body: Center(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Text(Env.configError(url: url) ?? ''),
        ),
      ),
    ),
  );
}
