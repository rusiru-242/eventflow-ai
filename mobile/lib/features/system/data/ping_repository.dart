import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/env/env.dart';
import '../../../core/network/api_exception.dart';
import '../../../core/network/dio_provider.dart';

class PingResult {
  const PingResult({required this.status, required this.version, required this.timestampUtc});

  factory PingResult.fromJson(Map<String, dynamic> json) {
    final status = json['status'];
    final version = json['version'];
    final timestamp = json['timestampUtc'];
    if (status is! String || version is! String || timestamp is! String) {
      throw const ApiException('Unexpected response from the EventFlow API.');
    }
    return PingResult(status: status, version: version, timestampUtc: DateTime.parse(timestamp).toUtc());
  }

  final String status;
  final String version;
  final DateTime timestampUtc;
}

abstract interface class PingRepository {
  Future<PingResult> ping();
}

class DioPingRepository implements PingRepository {
  const DioPingRepository(this._dio);

  final Dio _dio;

  @override
  Future<PingResult> ping() async {
    if (!Env.isApiConfigured) {
      throw const ApiException('API_BASE_URL is not configured (use --dart-define).');
    }
    try {
      final response = await _dio.get<Map<String, dynamic>>('/api/v1/ping');
      final data = response.data;
      if (data == null) throw const ApiException('Empty response from the EventFlow API.');
      return PingResult.fromJson(data);
    } on DioException catch (e) {
      final code = e.response?.statusCode;
      throw ApiException(
        code == null ? 'Unable to reach the EventFlow API.' : 'Request failed with status $code.',
        statusCode: code,
      );
    }
  }
}

final pingRepositoryProvider = Provider<PingRepository>((ref) => DioPingRepository(ref.watch(dioProvider)));

/// No automatic retry: the screen offers an explicit "Retry" action instead.
final pingProvider = FutureProvider.autoDispose<PingResult>(
  (ref) => ref.watch(pingRepositoryProvider).ping(),
  retry: (retryCount, error) => null,
);
