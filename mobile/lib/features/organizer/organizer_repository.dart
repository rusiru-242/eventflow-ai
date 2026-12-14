import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';
import '../../shared/models.dart';

class OrganizedEvent {
  OrganizedEvent.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      status = j['status'] as String,
      startsAt = j['startsAt'] as String?,
      endsAt = j['endsAt'] as String?,
      timeZone = j['timeZone'] as String;

  final String id;
  final String title;
  final String status;
  final String? startsAt;
  final String? endsAt;
  final String timeZone;
}

class ReadinessItem {
  ReadinessItem.fromJson(Map<String, dynamic> j)
    : label = j['label'] as String,
      ok = j['ok'] as bool,
      detail = j['detail'] as String,
      startsAt = j['startsAt'] as String?,
      endsAt = j['endsAt'] as String?,
      expiresAt = j['expiresAt'] as String?;

  final String label;
  final bool ok;
  final String detail;
  final String? startsAt;
  final String? endsAt;
  final String? expiresAt;
}

class Readiness {
  Readiness.fromJson(Map<String, dynamic> j)
    : items = (j['items'] as List).cast<Map<String, dynamic>>().map(ReadinessItem.fromJson).toList(),
      timeZone = j['timeZone'] as String;

  final List<ReadinessItem> items;
  final String timeZone;
}

class BudgetSummary {
  BudgetSummary.fromJson(Map<String, dynamic> j)
    : currency = j['currency'] as String,
      totalLimit = j['totalLimit'] as String,
      planned = j['planned'] as String,
      actual = j['actual'] as String,
      status = j['status'] as String;

  final String currency;
  final String totalLimit;
  final String planned;
  final String actual;
  final String status;
}

/// The latest approval request of an event.
class ApprovalState {
  const ApprovalState(this.status, this.approvals, this.minApprovals);

  final String status;
  final int approvals;
  final int minApprovals;
}

class EventOverview {
  const EventOverview({
    required this.event,
    required this.readiness,
    required this.budget,
    required this.registered,
    required this.approval,
  });

  final OrganizedEvent event;
  final Readiness readiness;

  /// Null when the event has no budget yet.
  final BudgetSummary? budget;
  final int registered;

  /// Null when the event was never submitted.
  final ApprovalState? approval;
}

class Attendee {
  Attendee.fromJson(Map<String, dynamic> j)
    : name = '${j['firstName']} ${j['lastName']}'.trim(),
      ticketTypeName = j['ticketTypeName'] as String,
      status = j['status'] as String,
      checkedInAt = j['checkedInAt'] as String?;

  final String name;
  final String ticketTypeName;
  final String status;
  final String? checkedInAt;
}

sealed class ScanResult {
  const ScanResult();
}

class ScanAccepted extends ScanResult {
  const ScanAccepted(this.name, this.ticketTypeName);

  final String name;
  final String ticketTypeName;
}

class ScanDuplicate extends ScanResult {
  const ScanDuplicate(this.checkedInAt);

  final String? checkedInAt;
}

/// The code is not a usable ticket for this event.
class ScanRejected extends ScanResult {
  const ScanRejected(this.reason);

  final String reason;
}

/// The check could not be made (offline, outside the check-in window, ...): the ticket was not judged.
class ScanFailed extends ScanResult {
  const ScanFailed(this.reason);

  final String reason;
}

class OrganizerRepository {
  OrganizerRepository(this._dio);

  final Dio _dio;

  Future<Map<String, dynamic>> _get(String path, [Map<String, dynamic>? query]) async =>
      (await _dio.get<Map<String, dynamic>>(path, queryParameters: query)).data!;

  Future<Paged<OrganizedEvent>> myEvents({int page = 1}) => guard(
    () async => Paged.fromJson(
      await _get('/api/v1/events/mine', {'page': page, 'pageSize': 50, 'sort': 'updatedAt:desc'}),
      OrganizedEvent.fromJson,
    ),
  );

  Future<EventOverview> overview(String eventId) => guard(() async {
    final base = '/api/v1/events/$eventId';
    final event = OrganizedEvent.fromJson(await _get(base));
    final readiness = Readiness.fromJson(await _get('$base/readiness'));
    BudgetSummary? budget;
    try {
      budget = BudgetSummary.fromJson(await _get('$base/budget'));
    } on DioException catch (e) {
      if (e.response?.statusCode != 404) rethrow;
    }
    final registered = await _get('$base/attendees', {'status': 'Registered', 'pageSize': 1});
    final approvals = (await _dio.get<List<dynamic>>('$base/approvals')).data!;
    final latest = approvals.isEmpty
        ? null
        : (approvals.first as Map<String, dynamic>)['request'] as Map<String, dynamic>;
    return EventOverview(
      event: event,
      readiness: readiness,
      budget: budget,
      registered: registered['totalCount'] as int,
      approval: latest == null
          ? null
          : ApprovalState(latest['status'] as String, latest['approvals'] as int, latest['minApprovals'] as int),
    );
  });

  Future<Paged<Attendee>> attendees(String eventId, {String query = '', int page = 1}) => guard(
    () async => Paged.fromJson(
      await _get('/api/v1/events/$eventId/attendees', {
        if (query.trim().isNotEmpty) 'q': query.trim(),
        'page': page,
        'pageSize': 100,
      }),
      Attendee.fromJson,
    ),
  );

  /// Checks a scanned code in. Every answer the door needs is a result, not an exception.
  Future<ScanResult> checkIn(String eventId, String payload) async {
    try {
      final response = await guard(
        () => _dio.post<Map<String, dynamic>>(
          '/api/v1/checkins/scan',
          data: {'eventId': eventId, 'payload': payload, 'deviceInfo': 'EventFlow mobile'},
        ),
      );
      return ScanAccepted(response.data!['displayName'] as String, response.data!['ticketTypeName'] as String);
    } on ApiException catch (e) {
      return switch (e.type) {
        'duplicate-check-in' => ScanDuplicate(e.extensions['checkedInAt'] as String?),
        'invalid-ticket' || 'wrong-event' || 'ticket-not-valid' => ScanRejected(e.message),
        // A payload the API will not even parse (too long, empty) is not a ticket either.
        _ => e.statusCode == 400 ? const ScanRejected('This is not an EventFlow ticket.') : ScanFailed(e.message),
      };
    }
  }
}

final organizerRepositoryProvider = Provider<OrganizerRepository>((ref) => OrganizerRepository(ref.watch(dioProvider)));

final myEventsProvider = FutureProvider.autoDispose<Paged<OrganizedEvent>>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(organizerRepositoryProvider).myEvents();
});

final eventOverviewProvider = FutureProvider.autoDispose.family<EventOverview, String>((ref, id) {
  ref.watch(userIdProvider);
  return ref.watch(organizerRepositoryProvider).overview(id);
});
