import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import 'hub_client.dart';
import 'notifications.dart';

/// Keeps the notification hub connected while somebody is signed in.
class LiveUpdates extends ConsumerStatefulWidget {
  const LiveUpdates({super.key, required this.child});

  final Widget child;

  @override
  ConsumerState<LiveUpdates> createState() => _LiveUpdatesState();
}

class _LiveUpdatesState extends ConsumerState<LiveUpdates> with WidgetsBindingObserver {
  HubClient? _client;
  ProviderSubscription<String?>? _user;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _user = ref.listenManual(userIdProvider, (_, userId) => _connect(userId), fireImmediately: true);
  }

  void _connect(String? userId) {
    unawaited(_client?.stop());
    _client = null;
    if (userId == null) return;
    _client = HubClient(
      dio: ref.read(dioProvider),
      connector: ref.read(hubConnectorProvider),
      accessToken: () => ref.read(tokenManagerProvider).accessToken,
      onConnected: _reload,
      onEvent: (target, arguments) {
        if (!mounted) return;
        if (target == 'unreadCountChanged') {
          final unread = (arguments.first as Map<String, dynamic>)['unread'] as int;
          ref.read(unreadCountProvider.notifier).set(unread);
        } else if (target == 'notificationCreated') {
          ref.invalidate(notificationsProvider);
        }
      },
    );
    // Not during build: the listener can fire while the first frame is being built.
    final client = _client!;
    scheduleMicrotask(client.start);
  }

  void _reload() {
    if (!mounted) return;
    ref.invalidate(unreadCountProvider);
    ref.invalidate(notificationsProvider);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) _client?.reconnectNow();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _user?.close();
    unawaited(_client?.stop());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}
