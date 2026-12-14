import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';
import '../../shared/models.dart';

class AppNotification {
  AppNotification.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      body = j['body'] as String,
      link = j['link'] as String?,
      createdAt = j['createdAt'] as String,
      readAt = j['readAt'] as String?;

  final String id;
  final String title;
  final String body;

  /// A path of the web app; see [mobileRouteFor].
  final String? link;
  final String createdAt;
  final String? readAt;

  bool get unread => readAt == null;
}

/// The app screen for a web link, or null when the page exists only on the web.
String? mobileRouteFor(String? link) {
  if (link == null) return null;
  final path = Uri.tryParse(link)?.path ?? '';
  if (path.startsWith('/app/tickets') || path.startsWith('/app/registrations')) return '/tickets';
  final event = RegExp(r'^/organizer/events/([0-9a-fA-F-]{36})').firstMatch(path);
  if (event != null) return '/events/${event[1]}';
  if (path.startsWith('/admin/approvals') || path.startsWith('/approver')) return '/approvals';
  return null;
}

class NotificationsRepository {
  NotificationsRepository(this._dio);

  final Dio _dio;

  Future<Paged<AppNotification>> list() => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/notifications', queryParameters: {'pageSize': 100});
    return Paged.fromJson(response.data!, AppNotification.fromJson);
  });

  Future<int> unreadCount() => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/notifications/unread-count');
    return response.data!['unread'] as int;
  });

  Future<void> markRead(String id) => guard(() => _dio.post<dynamic>('/api/v1/notifications/$id/read'));

  Future<void> markAllRead() => guard(() => _dio.post<dynamic>('/api/v1/notifications/read-all'));
}

final notificationsRepositoryProvider = Provider<NotificationsRepository>(
  (ref) => NotificationsRepository(ref.watch(dioProvider)),
);

final notificationsProvider = FutureProvider.autoDispose<Paged<AppNotification>>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(notificationsRepositoryProvider).list();
});

class UnreadCount extends AsyncNotifier<int> {
  @override
  Future<int> build() async {
    if (ref.watch(userIdProvider) == null) return 0;
    return ref.watch(notificationsRepositoryProvider).unreadCount();
  }

  /// The count pushed by the hub.
  void set(int value) => state = AsyncData(value);
}

final unreadCountProvider = AsyncNotifierProvider<UnreadCount, int>(UnreadCount.new);
