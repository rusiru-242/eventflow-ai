import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';
import '../../shared/models.dart';
import '../organizer/organizer_repository.dart';

class ApprovalRequest {
  ApprovalRequest.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      eventId = j['eventId'] as String,
      eventTitle = j['eventTitle'] as String,
      organizerName = j['organizerName'] as String,
      eventStartsAt = j['eventStartsAt'] as String?,
      status = j['status'] as String,
      policyName = j['policyName'] as String,
      requiredRole = j['requiredRole'] as String,
      minApprovals = j['minApprovals'] as int,
      approvals = j['approvals'] as int,
      requestedAt = j['requestedAt'] as String,
      budgetPlanned = j['budgetPlanned'] as String?,
      currency = j['currency'] as String?;

  final String id;
  final String eventId;
  final String eventTitle;
  final String organizerName;
  final String? eventStartsAt;
  final String status;
  final String policyName;
  final String requiredRole;
  final int minApprovals;
  final int approvals;
  final String requestedAt;
  final String? budgetPlanned;
  final String? currency;
}

class Decision {
  Decision.fromJson(Map<String, dynamic> j)
    : approverName = j['approverName'] as String,
      decision = j['decision'] as String,
      comment = j['comment'] as String?,
      isOverride = j['isOverride'] as bool,
      decidedAt = j['decidedAt'] as String;

  final String approverName;
  final String decision;
  final String? comment;
  final bool isOverride;
  final String decidedAt;
}

class RuleResult {
  RuleResult.fromJson(Map<String, dynamic> j)
    : name = j['ruleName'] as String,
      severity = j['severity'] as String,
      passed = j['passed'] as bool,
      message = j['message'] as String;

  final String name;
  final String severity;
  final bool passed;
  final String message;
}

class ApprovalDetail {
  ApprovalDetail.fromJson(Map<String, dynamic> j)
    : request = ApprovalRequest.fromJson(j['request'] as Map<String, dynamic>),
      decisions = (j['decisions'] as List).cast<Map<String, dynamic>>().map(Decision.fromJson).toList(),
      event = j['event'] as Map<String, dynamic>,
      budget = j['budget'] as Map<String, dynamic>?,
      reservation = j['reservation'] as Map<String, dynamic>?,
      allocations = (j['allocations'] as List).cast<Map<String, dynamic>>();

  final ApprovalRequest request;
  final List<Decision> decisions;

  /// Display-only sections, read where they are shown.
  final Map<String, dynamic> event;
  final Map<String, dynamic>? budget;
  final Map<String, dynamic>? reservation;
  final List<Map<String, dynamic>> allocations;

  List<RuleResult> get rules {
    final evaluation = budget?['evaluation'] as Map<String, dynamic>?;
    return (evaluation?['results'] as List?)?.cast<Map<String, dynamic>>().map(RuleResult.fromJson).toList() ??
        const [];
  }
}

enum DecisionKind {
  approve('Approve', 'Approve'),
  requestChanges('RequestChanges', 'Request changes'),
  reject('Reject', 'Reject');

  const DecisionKind(this.api, this.label);

  final String api;
  final String label;
}

/// Why this decision cannot be sent yet, or null. The API enforces the same: a comment for rejecting or asking for
/// changes, and always a reason for an override.
String? commentProblem(DecisionKind kind, String comment, {required bool override}) {
  final empty = comment.trim().isEmpty;
  if (override && empty) return 'An override needs a reason.';
  if (kind != DecisionKind.approve && empty) return 'Say why, so the organizer can act on it.';
  if (comment.length > 2000) return 'Use at most 2000 characters.';
  return null;
}

class ApproverRepository {
  ApproverRepository(this._dio);

  final Dio _dio;

  Future<Paged<ApprovalRequest>> inbox() => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>(
      '/api/v1/approvals',
      queryParameters: {'status': 'Pending', 'pageSize': 100},
    );
    return Paged.fromJson(response.data!, ApprovalRequest.fromJson);
  });

  Future<ApprovalDetail> detail(String id) => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/approvals/$id');
    return ApprovalDetail.fromJson(response.data!);
  });

  Future<Readiness> readiness(String eventId) => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/events/$eventId/readiness');
    return Readiness.fromJson(response.data!);
  });

  Future<void> decide(String id, DecisionKind kind, String comment, {bool override = false}) => guard(
    () => _dio.post<dynamic>(
      '/api/v1/approvals/$id/decisions',
      data: {'decision': kind.api, 'comment': comment.trim().isEmpty ? null : comment.trim(), 'override': override},
    ),
  );
}

final approverRepositoryProvider = Provider<ApproverRepository>((ref) => ApproverRepository(ref.watch(dioProvider)));

final approvalInboxProvider = FutureProvider.autoDispose<Paged<ApprovalRequest>>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(approverRepositoryProvider).inbox();
});

final approvalDetailProvider = FutureProvider.autoDispose.family<ApprovalDetail, String>((ref, id) {
  ref.watch(userIdProvider);
  return ref.watch(approverRepositoryProvider).detail(id);
});

final approvalReadinessProvider = FutureProvider.autoDispose.family<Readiness, String>(
  (ref, eventId) => ref.watch(approverRepositoryProvider).readiness(eventId),
);
