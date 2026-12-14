import 'package:dio/dio.dart';

/// A user-presentable API failure, read from the API's ProblemDetails. Never carries tokens or server internals.
class ApiException implements Exception {
  const ApiException(
    this.message, {
    this.statusCode,
    this.type,
    this.fieldErrors = const {},
    this.extensions = const {},
    this.offline = false,
  });

  factory ApiException.from(DioException e) {
    final response = e.response;
    if (response == null) {
      return const ApiException('Cannot reach EventFlow. Check your internet connection and try again.', offline: true);
    }
    final status = response.statusCode;
    final data = response.data;
    final problem = data is Map<String, dynamic> ? data : const <String, dynamic>{};
    final errors = <String, String>{};
    final raw = problem['errors'];
    if (raw is Map<String, dynamic>) {
      for (final entry in raw.entries) {
        final value = entry.value;
        if (value is List && value.isNotEmpty) errors[entry.key.toLowerCase()] = value.join(' ');
      }
    }
    final title = problem['detail'] ?? problem['title'];
    final message = switch (status) {
      429 => 'Too many requests. Wait a moment and try again.',
      final s? when s >= 500 => 'EventFlow is having trouble right now. Try again shortly.',
      _ => errors.isNotEmpty ? errors.values.join(' ') : (title is String ? title : 'Request failed ($status).'),
    };
    final type = problem['type'];
    return ApiException(
      message,
      statusCode: status,
      type: type is String ? type.split(':').last : null,
      fieldErrors: errors,
      extensions: problem,
    );
  }

  final String message;
  final int? statusCode;

  /// The problem slug, e.g. `duplicate-check-in`.
  final String? type;

  /// Validation messages by lower-cased field name.
  final Map<String, String> fieldErrors;
  final Map<String, dynamic> extensions;
  final bool offline;

  @override
  String toString() => message;
}

/// Runs a request and turns transport failures into [ApiException].
Future<T> guard<T>(Future<T> Function() request) async {
  try {
    return await request();
  } on DioException catch (e) {
    throw ApiException.from(e);
  }
}
