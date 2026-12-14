import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';

typedef Reply = ({int status, Object? body});

Reply ok([Object? body]) => (status: 200, body: body);

Reply problem(int status, String slug, String detail, [Map<String, dynamic> extra = const {}]) =>
    (status: status, body: {'type': 'urn:eventflow:problems:$slug', 'title': detail, 'detail': detail, ...extra});

const eventId = '11111111-1111-1111-1111-111111111111';
const ticketId = '22222222-2222-2222-2222-222222222222';
const approvalId = '33333333-3333-3333-3333-333333333333';

const _attendeePermissions = ['registrations.create', 'registrations.manage_own'];
const rolePermissions = <String, List<String>>{
  'attendee': _attendeePermissions,
  'organizer': [..._attendeePermissions, 'events.read_own', 'attendees.read_own_events', 'checkin.perform_own_events'],
  'approver': [..._attendeePermissions, 'approvals.decide_assigned'],
  'admin': [..._attendeePermissions, 'events.read_own', 'approvals.decide_assigned', 'approvals.override'],
};

/// A small in-memory EventFlow API behind Dio, with the same paths, shapes and error types as the real one.
class FakeApi implements HttpClientAdapter {
  final List<String> calls = [];
  final Map<String, Object?> bodies = {};

  /// Every request fails like a phone without a connection.
  bool offline = false;

  /// Delays token refreshes until this completes.
  Future<void>? holdRefresh;

  /// Responses replaced per "METHOD /path"; wins over the built-in behaviour.
  final Map<String, FutureOr<Reply> Function(RequestOptions request)> overrides = {};

  bool registered = false;
  bool checkedIn = false;
  String approvalStatus = 'Pending';
  final List<Map<String, dynamic>> notifications = [];

  int _serial = 0;
  final Set<String> _accessTokens = {};
  final Map<String, String> _accessRoles = {};
  final Map<String, String> _refreshTokens = {};

  int count(String call) => calls.where((c) => c == call).length;

  /// Every access token stops working, as when it expires.
  void expireAccessTokens() => _accessTokens.clear();

  void revokeSessions() {
    _accessTokens.clear();
    _refreshTokens.clear();
  }

  void addNotification(String title, {String body = 'Something happened.', String? link}) => notifications.insert(0, {
    'id': 'n${notifications.length + 1}',
    'type': 'registration.confirmed',
    'title': title,
    'body': body,
    'link': link,
    'createdAt': DateTime.now().toUtc().toIso8601String(),
    'readAt': null,
  });

  int get unread => notifications.where((n) => n['readAt'] == null).length;

  Map<String, dynamic> _tokens(String role) {
    _serial++;
    final access = 'access-$_serial';
    final refresh = 'refresh-$_serial';
    _accessTokens.add(access);
    _accessRoles[access] = role;
    _refreshTokens[refresh] = role;
    return {'accessToken': access, 'refreshToken': refresh, 'expiresIn': 900};
  }

  Map<String, dynamic> me(String role) => {
    'id': 'user-$role',
    'email': '$role@eventflow.test',
    'firstName': role[0].toUpperCase() + role.substring(1),
    'lastName': 'Tester',
    'timeZone': 'Asia/Colombo',
    'roles': [role],
    'permissions': rolePermissions[role],
  };

  static Map<String, dynamic> _page(List<Object?> items) => {
    'items': items,
    'page': 1,
    'pageSize': 100,
    'totalCount': items.length,
    'totalPages': 1,
  };

  static const _event = {
    'id': eventId,
    'title': 'Colombo Tech Summit',
    'slug': 'colombo-tech-summit',
    'status': 'Scheduled',
    'description': 'A day of talks about building software.',
    'category': {'name': 'Technology', 'slug': 'technology'},
    'startsAt': '2027-02-10T03:30:00Z',
    'endsAt': '2027-02-10T11:30:00Z',
    'timeZone': 'Asia/Colombo',
    'venueCity': 'Colombo',
    'seatsRemaining': 12,
    'priceFrom': '0.00',
    'currency': 'LKR',
    'visibility': 'Public',
    'expectedAttendance': 200,
    'updatedAt': '2026-12-01T00:00:00Z',
    'ticketTypes': [
      {
        'id': 'type-general',
        'name': 'General admission',
        'price': '0.00',
        'currency': 'LKR',
        'remaining': 12,
        'salesOpen': true,
        'soldOut': false,
      },
    ],
  };

  Map<String, dynamic> get _approval => {
    'id': approvalId,
    'eventId': eventId,
    'eventTitle': _event['title'],
    'eventStatus': 'UnderReview',
    'organizerId': 'user-organizer',
    'organizerName': 'Organizer Tester',
    'eventStartsAt': _event['startsAt'],
    'eventEndsAt': _event['endsAt'],
    'status': approvalStatus,
    'policyName': 'Standard events',
    'requiredRole': 'Approver',
    'minApprovals': 1,
    'approvals': approvalStatus == 'Approved' ? 1 : 0,
    'requestedAt': '2026-12-12T08:00:00Z',
    'budgetPlanned': '150000.00',
    'currency': 'LKR',
  };

  static const _readiness = {
    'timeZone': 'Asia/Colombo',
    'items': [
      {'key': 'venue', 'label': 'Venue reserved', 'ok': true, 'detail': 'Set.'},
      {
        'key': 'schedule',
        'label': 'Schedule',
        'ok': false,
        'detail': 'Not set.',
        'startsAt': '2027-02-10T03:30:00Z',
        'endsAt': '2027-02-10T11:30:00Z',
      },
    ],
  };

  static const _budget = {
    'currency': 'LKR',
    'totalLimit': '200000.00',
    'planned': '150000.00',
    'actual': '0.00',
    'remaining': '200000.00',
    'status': 'Submitted',
    'items': [
      {'category': 'Catering', 'description': 'Lunch and tea', 'quantity': 200, 'amount': '150000.00'},
    ],
    'evaluation': {
      'hasBlockingFailures': false,
      'warningCount': 1,
      'results': [
        {'ruleName': 'Catering share', 'severity': 'Warning', 'passed': false, 'message': 'Catering is above 40%.'},
      ],
    },
  };

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancel) async {
    final route = '${options.method} ${options.uri.path}';
    calls.add(route);
    bodies[route] = options.data;
    if (offline) throw DioException.connectionError(requestOptions: options, reason: 'offline');
    if (route == 'POST /api/v1/auth/refresh') await holdRefresh;
    final override = overrides[route];
    final reply = override != null ? await override(options) : _handle(options, route);
    return ResponseBody.fromString(
      reply.body == null ? '' : jsonEncode(reply.body),
      reply.status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}

  Reply _handle(RequestOptions request, String route) {
    final data = request.data is Map ? request.data as Map : const <String, dynamic>{};
    if (route == 'POST /api/v1/auth/login') {
      final role = (data['email'] as String).split('@').first;
      if (!rolePermissions.containsKey(role) || data['password'] != 'Passw0rd!x') {
        return problem(401, 'invalid-credentials', 'Wrong e-mail or password.');
      }
      return ok(_tokens(role));
    }
    if (route == 'POST /api/v1/auth/refresh') {
      // Rotation: a refresh token works once.
      final role = _refreshTokens.remove(data['refreshToken']);
      return role == null ? problem(401, 'invalid-token', 'Sign in again.') : ok(_tokens(role));
    }
    if (route.startsWith('POST /api/v1/auth/')) return ok();

    final public = route.startsWith('GET /api/v1/events/public') || route == 'GET /api/v1/event-categories';
    final token = (request.headers['Authorization'] as String?)?.replaceFirst('Bearer ', '');
    final role = _accessTokens.contains(token) ? _accessRoles[token] : null;
    if (role == null && !public) return problem(401, 'unauthorized', 'Sign in first.');

    switch (route) {
      case 'GET /api/v1/me':
        return ok(me(role!));
      case 'GET /api/v1/event-categories':
        return ok([
          {'slug': 'technology', 'name': 'Technology'},
        ]);
      case 'GET /api/v1/events/public':
        final query = (request.uri.queryParameters['q'] ?? '').toLowerCase();
        return ok(_page([if ((_event['title']! as String).toLowerCase().contains(query)) _event]));
      case 'GET /api/v1/events/public/colombo-tech-summit':
        return ok(_event);
      case 'GET /api/v1/me/registrations':
        return ok(
          _page([
            if (registered)
              {
                'id': 'reg-1',
                'status': 'Registered',
                'ticketId': ticketId,
                'ticketTypeName': 'General admission',
                'event': _event,
              },
          ]),
        );
      case 'GET /api/v1/me/waitlist':
        return ok(_page([]));
      case 'POST /api/v1/events/$eventId/registrations':
        registered = true;
        addNotification('Registration confirmed', link: '/app/tickets');
        return ok({'id': 'reg-1'});
      case 'DELETE /api/v1/registrations/reg-1':
        registered = false;
        return ok();
      case 'GET /api/v1/me/tickets':
        return ok(
          _page([
            if (registered)
              {
                'id': ticketId,
                'status': checkedIn ? 'Used' : 'Valid',
                'ticketTypeName': 'General admission',
                'event': _event,
              },
          ]),
        );
      case 'GET /api/v1/tickets/$ticketId/qr':
        return ok({'payload': 'EF1.$ticketId.signature'});
      case 'GET /api/v1/events/mine':
        return ok(_page([_event]));
      case 'GET /api/v1/events/$eventId':
        return ok(_event);
      case 'GET /api/v1/events/$eventId/readiness':
        return ok(_readiness);
      case 'GET /api/v1/events/$eventId/budget':
        return ok(_budget);
      case 'GET /api/v1/events/$eventId/attendees':
        return ok(
          _page([
            {
              'registrationId': 'reg-1',
              'firstName': 'Attendee',
              'lastName': 'Tester',
              'email': 'attendee@eventflow.test',
              'ticketTypeName': 'General admission',
              'status': 'Registered',
              'ticketStatus': checkedIn ? 'Used' : 'Valid',
              'checkedInAt': checkedIn ? DateTime.now().toUtc().toIso8601String() : null,
            },
          ]),
        );
      case 'GET /api/v1/events/$eventId/approvals':
        return ok([
          {'request': _approval, 'decisions': <Object>[]},
        ]);
      case 'POST /api/v1/checkins/scan':
        if (!(data['payload'] as String).startsWith('EF1.$ticketId')) {
          return problem(422, 'invalid-ticket', 'This is not a ticket for this event.');
        }
        if (checkedIn) {
          return problem(409, 'duplicate-check-in', 'Already checked in.', {
            'checkedInAt': DateTime.now().toUtc().toIso8601String(),
          });
        }
        checkedIn = true;
        return ok({
          'ticketId': ticketId,
          'displayName': 'Attendee Tester',
          'ticketTypeName': 'General admission',
          'checkedInAt': DateTime.now().toUtc().toIso8601String(),
        });
      case 'GET /api/v1/approvals':
        return ok(_page([if (approvalStatus == 'Pending') _approval]));
      case 'GET /api/v1/approvals/$approvalId':
        return ok({
          'request': _approval,
          'decisions': <Object>[],
          'event': {..._event, 'organizerName': 'Organizer Tester', 'categoryName': 'Technology'},
          'budget': _budget,
          'reservation': {'venueName': 'Lotus Hall', 'status': 'Held'},
          'allocations': [
            {'equipmentName': 'Projector', 'quantity': 2, 'status': 'Reserved'},
          ],
        });
      case 'POST /api/v1/approvals/$approvalId/decisions':
        approvalStatus = switch (data['decision']) {
          'Approve' => 'Approved',
          'Reject' => 'Rejected',
          _ => 'ChangesRequested',
        };
        return ok();
      case 'GET /api/v1/notifications':
        return ok(_page(notifications));
      case 'GET /api/v1/notifications/unread-count':
        return ok({'unread': unread});
      case 'POST /api/v1/notifications/read-all':
        for (final n in notifications) {
          n['readAt'] ??= DateTime.now().toUtc().toIso8601String();
        }
        return ok({'unread': 0});
      case 'POST /hubs/notifications/negotiate':
        return ok({'connectionId': 'c1', 'connectionToken': 'ct1', 'negotiateVersion': 1});
      case 'GET /api/v1/me/devices':
        return ok([
          {'id': 'd1', 'platform': 'android', 'lastSeenAt': '2026-12-12T08:00:00Z', 'currentSession': true},
        ]);
      case 'GET /api/v1/me/notification-preferences':
        return ok({
          'channels': ['InApp', 'Email', 'Push'],
          'types': ['registration.confirmed', 'approval.requested'],
          'items': <Object>[],
        });
    }
    if (request.method == 'POST' && route.endsWith('/read')) {
      final parts = request.uri.path.split('/');
      for (final n in notifications) {
        if (n['id'] == parts[parts.length - 2]) n['readAt'] = DateTime.now().toUtc().toIso8601String();
      }
      return ok();
    }
    return problem(404, 'not-found', 'Not found.');
  }
}
