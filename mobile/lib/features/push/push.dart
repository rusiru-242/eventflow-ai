import 'dart:async';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:permission_handler/permission_handler.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';

/// The provider boundary. Firebase (Phase 19) implements this; until then there is no token and nothing is registered.
abstract interface class PushTokenProvider {
  bool get isAvailable;

  Future<String?> token();

  /// New tokens issued by the provider while the app runs.
  Stream<String> get changes;
}

class NoPushTokenProvider implements PushTokenProvider {
  const NoPushTokenProvider();

  @override
  bool get isAvailable => false;

  @override
  Future<String?> token() async => null;

  @override
  Stream<String> get changes => const Stream.empty();
}

/// Asks the operating system for permission to show notifications.
abstract interface class NotificationPermission {
  Future<bool> request();
}

class SystemNotificationPermission implements NotificationPermission {
  const SystemNotificationPermission();

  @override
  Future<bool> request() async => (await Permission.notification.request()).isGranted;
}

final pushTokenProviderProvider = Provider<PushTokenProvider>((ref) => const NoPushTokenProvider());
final notificationPermissionProvider = Provider<NotificationPermission>((ref) => const SystemNotificationPermission());
final devicePlatformProvider = Provider<String>((ref) => Platform.isIOS ? 'ios' : 'android');

class PushService {
  PushService(this._ref);

  final Ref _ref;

  /// Registers this phone when there is a provider and the user allows it. Returns what to tell the user.
  Future<String> enable() async {
    final provider = _ref.read(pushTokenProviderProvider);
    if (!provider.isAvailable) return 'Push notifications are not switched on yet. Alerts still arrive in the app.';
    if (!await _ref.read(notificationPermissionProvider).request()) {
      return 'Notifications are blocked. Allow them in the system settings.';
    }
    final token = await provider.token();
    if (token == null) return 'This phone has no push address yet. Try again later.';
    await register(token);
    return 'Push notifications are on.';
  }

  /// Idempotent; the API ties the registration to this session, so signing out removes it.
  Future<void> register(String token) async {
    try {
      await _ref
          .read(dioProvider)
          .post<dynamic>('/api/v1/me/devices', data: {'platform': _ref.read(devicePlatformProvider), 'token': token});
    } on DioException {
      // Not important enough to interrupt anyone: the next start registers again.
    }
  }
}

final pushServiceProvider = Provider<PushService>(PushService.new);

/// Registers the phone after sign-in and whenever the provider issues a new token.
class PushRegistrar extends ConsumerStatefulWidget {
  const PushRegistrar({super.key, required this.child});

  final Widget child;

  @override
  ConsumerState<PushRegistrar> createState() => _PushRegistrarState();
}

class _PushRegistrarState extends ConsumerState<PushRegistrar> {
  StreamSubscription<String>? _changes;

  @override
  void initState() {
    super.initState();
    ref.listenManual(userIdProvider, fireImmediately: true, (_, userId) {
      unawaited(_changes?.cancel());
      _changes = null;
      if (userId == null || !ref.read(pushTokenProviderProvider).isAvailable) return;
      unawaited(ref.read(pushServiceProvider).enable());
      _changes = ref.read(pushTokenProviderProvider).changes.listen(ref.read(pushServiceProvider).register);
    });
  }

  @override
  void dispose() {
    unawaited(_changes?.cancel());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}
