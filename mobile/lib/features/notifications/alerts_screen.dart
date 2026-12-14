import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format/format.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import 'notifications.dart';

class AlertsScreen extends ConsumerWidget {
  const AlertsScreen({super.key});

  Future<void> _act(BuildContext context, WidgetRef ref, Future<void> Function() action) async {
    try {
      await action();
      ref.invalidate(notificationsProvider);
      ref.invalidate(unreadCountProvider);
    } on ApiException catch (e) {
      if (context.mounted) showMessage(context, e.message);
    }
  }

  Future<void> _open(BuildContext context, WidgetRef ref, AppNotification notification) async {
    final repository = ref.read(notificationsRepositoryProvider);
    final route = mobileRouteFor(notification.link);
    if (notification.unread) await _act(context, ref, () => repository.markRead(notification.id));
    if (route != null && context.mounted) context.go(route);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) => AsyncView(
    value: ref.watch(notificationsProvider),
    onRefresh: () => ref.refresh(notificationsProvider.future),
    isEmpty: (page) => page.items.isEmpty,
    empty: const MessageView(icon: Icons.notifications_none, title: 'No notifications'),
    builder: (page) => PageList(
      children: [
        if (page.items.any((n) => n.unread))
          Align(
            alignment: Alignment.centerRight,
            child: TextButton(
              onPressed: () => _act(context, ref, ref.read(notificationsRepositoryProvider).markAllRead),
              child: const Text('Mark all read'),
            ),
          ),
        for (final n in page.items)
          Card(
            child: Semantics(
              label: n.unread ? 'Unread' : null,
              child: ListTile(
                leading: Icon(n.unread ? Icons.circle : Icons.circle_outlined, size: 12),
                title: Text(n.title, style: TextStyle(fontWeight: n.unread ? FontWeight.w700 : null)),
                subtitle: Text('${n.body}\n${Format.ago(n.createdAt)}'),
                onTap: () => _open(context, ref, n),
              ),
            ),
          ),
      ],
    ),
  );
}
