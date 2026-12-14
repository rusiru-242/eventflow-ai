import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';

class Device {
  const Device({required this.id, required this.platform, required this.lastSeenAt, required this.currentSession});

  factory Device.fromJson(Map<String, dynamic> j) => Device(
    id: j['id'] as String,
    platform: j['platform'] as String,
    lastSeenAt: j['lastSeenAt'] as String,
    currentSession: j['currentSession'] as bool,
  );

  final String id;
  final String platform;
  final String lastSeenAt;
  final bool currentSession;
}

/// Which notification types arrive on which channel.
class Preferences {
  const Preferences({required this.channels, required this.types, required this.enabled});

  factory Preferences.fromJson(Map<String, dynamic> j) => Preferences(
    channels: (j['channels'] as List).cast<String>(),
    types: (j['types'] as List).cast<String>().where((t) => t != '*').toList(),
    enabled: {
      for (final item in (j['items'] as List).cast<Map<String, dynamic>>())
        key(item['channel'] as String, item['type'] as String): item['enabled'] as bool,
    },
  );

  static String key(String channel, String type) => '$channel|$type';

  final List<String> channels;
  final List<String> types;
  final Map<String, bool> enabled;
}

class AccountRepository {
  AccountRepository(this._dio);

  final Dio _dio;

  Future<void> updateProfile(String firstName, String lastName, String timeZone) => guard(
    () => _dio.put<void>(
      '/api/v1/me/profile',
      data: {'firstName': firstName.trim(), 'lastName': lastName.trim(), 'timeZone': timeZone.trim()},
    ),
  );

  /// The API ends every session afterwards.
  Future<void> changePassword(String current, String next) => guard(
    () => _dio.post<void>('/api/v1/me/change-password', data: {'currentPassword': current, 'newPassword': next}),
  );

  Future<List<Device>> devices() => guard(() async {
    final response = await _dio.get<List<dynamic>>('/api/v1/me/devices');
    return response.data!.cast<Map<String, dynamic>>().map(Device.fromJson).toList();
  });

  Future<void> removeDevice(String id) => guard(() => _dio.delete<void>('/api/v1/me/devices/$id'));

  Future<Preferences> preferences() => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/me/notification-preferences');
    return Preferences.fromJson(response.data!);
  });

  Future<Preferences> setPreference(String channel, String type, bool enabled) => guard(() async {
    final response = await _dio.put<Map<String, dynamic>>(
      '/api/v1/me/notification-preferences',
      data: {
        'items': [
          {'channel': channel, 'type': type, 'enabled': enabled},
        ],
      },
    );
    return Preferences.fromJson(response.data!);
  });
}

final accountRepositoryProvider = Provider<AccountRepository>((ref) => AccountRepository(ref.watch(dioProvider)));

final devicesProvider = FutureProvider.autoDispose<List<Device>>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(accountRepositoryProvider).devices();
});

final preferencesProvider = FutureProvider.autoDispose<Preferences>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(accountRepositoryProvider).preferences();
});
