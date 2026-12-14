import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';
import '../../core/network/auth_interceptor.dart';

/// The anonymous account calls. Signing in and out is the session controller's job.
class AuthRepository {
  AuthRepository(this._dio);

  final Dio _dio;

  Future<void> _post(String path, Map<String, dynamic> body) => guard(
    () => _dio.post<dynamic>(
      path,
      data: body,
      options: Options(extra: {AuthInterceptor.anonymous: true}),
    ),
  );

  Future<void> register({
    required String email,
    required String password,
    required String firstName,
    required String lastName,
    required String timeZone,
  }) => _post('/api/v1/auth/register', {
    'email': email.trim(),
    'password': password,
    'firstName': firstName.trim(),
    'lastName': lastName.trim(),
    'timeZone': timeZone,
  });

  Future<void> forgotPassword(String email) => _post('/api/v1/auth/forgot-password', {'email': email.trim()});

  Future<void> resetPassword(EmailLink link, String newPassword) =>
      _post('/api/v1/auth/reset-password', {'userId': link.userId, 'token': link.token, 'newPassword': newPassword});

  Future<void> confirmEmail(EmailLink link) =>
      _post('/api/v1/auth/confirm-email', {'userId': link.userId, 'token': link.token});
}

final authRepositoryProvider = Provider<AuthRepository>((ref) => AuthRepository(ref.watch(dioProvider)));

/// The `userId` and `token` of a confirmation or reset link pasted from the e-mail. The e-mails link to the web app;
/// pasting the link here does the same in the app.
class EmailLink {
  const EmailLink(this.userId, this.token);

  static EmailLink? parse(String text) {
    final uri = Uri.tryParse(text.trim());
    final userId = uri?.queryParameters['userId'];
    final token = uri?.queryParameters['token'];
    if (userId == null || token == null || userId.isEmpty || token.isEmpty) return null;
    return EmailLink(userId, token);
  }

  final String userId;
  final String token;
}

/// The API's password rule, checked before sending.
String? passwordProblem(String password) {
  if (password.length < 10) return 'Use at least 10 characters.';
  final classes = [
    RegExp('[a-z]'),
    RegExp('[A-Z]'),
    RegExp('[0-9]'),
    RegExp('[^a-zA-Z0-9]'),
  ].where((r) => r.hasMatch(password)).length;
  return classes < 3 ? 'Mix at least 3 of: lower case, upper case, digits, symbols.' : null;
}
