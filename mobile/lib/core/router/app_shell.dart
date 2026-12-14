import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../features/notifications/notifications.dart';
import '../auth/session.dart';
import '../theme/app_tokens.dart';
import 'destinations.dart';

/// The tab pages: title bar, account button, offline banner and the permission-based bottom bar.
class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.path, required this.child});

  final String path;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    if (session is! SignedIn) return const Scaffold();
    final destinations = destinationsFor(session.me);
    final index = destinations.indexWhere((d) => path == d.path);
    final unread = ref.watch(unreadCountProvider).value ?? 0;
    final palette = AppPalette.of(context);

    Widget icon(Destination d, IconData data) => d == alertsDestination && unread > 0
        ? Badge.count(
            count: unread,
            child: Icon(data, semanticLabel: '$unread unread'),
          )
        : Icon(data);

    return Scaffold(
      appBar: AppBar(
        title: Text(destinations[index < 0 ? 0 : index].label),
        actions: [
          IconButton(
            tooltip: 'Account',
            icon: const Icon(Icons.account_circle_outlined),
            onPressed: () => context.push('/account'),
          ),
        ],
      ),
      body: Column(
        children: [
          if (session.offline)
            Semantics(
              liveRegion: true,
              child: Material(
                color: palette.statusWarning,
                child: ListTile(
                  leading: Icon(Icons.cloud_off_outlined, color: palette.statusWarningForeground),
                  title: Text('Offline', style: TextStyle(color: palette.statusWarningForeground)),
                  trailing: TextButton(
                    onPressed: () => ref.read(sessionProvider.notifier).restore(),
                    child: Text('Reconnect', style: TextStyle(color: palette.statusWarningForeground)),
                  ),
                ),
              ),
            ),
          Expanded(child: child),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: index < 0 ? 0 : index,
        onDestinationSelected: (i) => context.go(destinations[i].path),
        destinations: [
          for (final d in destinations)
            NavigationDestination(icon: icon(d, d.icon), selectedIcon: icon(d, d.selectedIcon), label: d.label),
        ],
      ),
    );
  }
}
