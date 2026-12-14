import 'dart:convert';
import 'dart:math';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/secure_store.dart';
import '../../core/auth/session.dart';
import '../../core/network/api_client.dart';
import '../../core/network/api_exception.dart';
import '../../shared/models.dart';

class EventSummary {
  EventSummary.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      slug = j['slug'] as String,
      categoryName = (j['category'] as Map<String, dynamic>)['name'] as String,
      startsAt = j['startsAt'] as String?,
      endsAt = j['endsAt'] as String?,
      timeZone = j['timeZone'] as String,
      venueCity = j['venueCity'] as String?,
      seatsRemaining = j['seatsRemaining'] as int?,
      priceFrom = j['priceFrom'] as String?,
      currency = j['currency'] as String?;

  final String id;
  final String title;
  final String slug;
  final String categoryName;
  final String? startsAt;
  final String? endsAt;
  final String timeZone;
  final String? venueCity;
  final int? seatsRemaining;
  final String? priceFrom;
  final String? currency;
}

class TicketType {
  TicketType.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      name = j['name'] as String,
      price = j['price'] as String,
      currency = j['currency'] as String,
      remaining = j['remaining'] as int,
      salesOpen = j['salesOpen'] as bool,
      soldOut = j['soldOut'] as bool;

  final String id;
  final String name;
  final String price;
  final String currency;
  final int remaining;
  final bool salesOpen;
  final bool soldOut;
}

class EventDetail {
  EventDetail.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      description = j['description'] as String? ?? '',
      categoryName = (j['category'] as Map<String, dynamic>)['name'] as String,
      startsAt = j['startsAt'] as String?,
      endsAt = j['endsAt'] as String?,
      timeZone = j['timeZone'] as String,
      venueCity = j['venueCity'] as String?,
      ticketTypes = (j['ticketTypes'] as List).cast<Map<String, dynamic>>().map(TicketType.fromJson).toList();

  final String id;
  final String title;
  final String description;
  final String categoryName;
  final String? startsAt;
  final String? endsAt;
  final String timeZone;
  final String? venueCity;
  final List<TicketType> ticketTypes;
}

/// The caller's registration or waitlist place for an event.
class Booking {
  const Booking({required this.id, required this.ticketTypeName, this.ticketId, this.position});

  final String id;
  final String ticketTypeName;
  final String? ticketId;

  /// Waitlist position; null for a registration.
  final int? position;
}

class Category {
  const Category(this.slug, this.name);

  final String slug;
  final String name;
}

/// A ticket with everything needed to show its QR code without a connection.
class Ticket {
  const Ticket({
    required this.id,
    required this.eventTitle,
    required this.typeName,
    required this.status,
    required this.startsAt,
    required this.endsAt,
    required this.timeZone,
    this.qrPayload,
  });

  Ticket.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      eventTitle = j['eventTitle'] as String,
      typeName = j['typeName'] as String,
      status = j['status'] as String,
      startsAt = j['startsAt'] as String?,
      endsAt = j['endsAt'] as String?,
      timeZone = j['timeZone'] as String,
      qrPayload = j['qrPayload'] as String?;

  final String id;
  final String eventTitle;
  final String typeName;
  final String status;
  final String? startsAt;
  final String? endsAt;
  final String timeZone;

  /// The signed payload; a credential, so it is only kept in secure storage.
  final String? qrPayload;

  Map<String, dynamic> toJson() => {
    'id': id,
    'eventTitle': eventTitle,
    'typeName': typeName,
    'status': status,
    'startsAt': startsAt,
    'endsAt': endsAt,
    'timeZone': timeZone,
    'qrPayload': qrPayload,
  };
}

class TicketList {
  const TicketList(this.tickets, {this.offline = false});

  final List<Ticket> tickets;

  /// Read from the phone because the API could not be reached.
  final bool offline;
}

class EventFilter {
  const EventFilter({this.query = '', this.category, this.days});

  final String query;
  final String? category;

  /// Only events starting in the next this many days.
  final int? days;

  EventFilter copyWith({String? query, String? Function()? category, int? Function()? days}) => EventFilter(
    query: query ?? this.query,
    category: category == null ? this.category : category(),
    days: days == null ? this.days : days(),
  );

  @override
  bool operator ==(Object other) =>
      other is EventFilter && other.query == query && other.category == category && other.days == days;

  @override
  int get hashCode => Object.hash(query, category, days);
}

/// A random key that makes a retried POST create nothing twice.
String newIdempotencyKey() {
  final random = Random.secure();
  return List.generate(16, (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
}

class AttendeeRepository {
  AttendeeRepository(this._dio, this._store);

  final Dio _dio;
  final SecureStore _store;

  Future<Paged<EventSummary>> events(EventFilter filter, {int page = 1, DateTime? now}) => guard(() async {
    final from = (now ?? DateTime.now()).toUtc();
    final response = await _dio.get<Map<String, dynamic>>(
      '/api/v1/events/public',
      queryParameters: {
        if (filter.query.trim().isNotEmpty) 'q': filter.query.trim(),
        'category': ?filter.category,
        if (filter.days != null) ...{
          'from': from.toIso8601String(),
          'to': from.add(Duration(days: filter.days!)).toIso8601String(),
        },
        'page': page,
        'pageSize': 20,
      },
    );
    return Paged.fromJson(response.data!, EventSummary.fromJson);
  });

  Future<List<Category>> categories() => guard(() async {
    final response = await _dio.get<List<dynamic>>('/api/v1/event-categories');
    return [
      for (final c in response.data!.cast<Map<String, dynamic>>()) Category(c['slug'] as String, c['name'] as String),
    ];
  });

  Future<EventDetail> event(String slug) => guard(() async {
    final response = await _dio.get<Map<String, dynamic>>('/api/v1/events/public/${Uri.encodeComponent(slug)}');
    return EventDetail.fromJson(response.data!);
  });

  Future<List<Map<String, dynamic>>> _mine(String path) async {
    final response = await _dio.get<Map<String, dynamic>>(path, queryParameters: {'pageSize': 100});
    return (response.data!['items'] as List).cast<Map<String, dynamic>>();
  }

  /// The active registration or waitlist place for [eventId], if any.
  Future<Booking?> booking(String eventId) => guard(() async {
    for (final r in await _mine('/api/v1/me/registrations')) {
      if ((r['event'] as Map<String, dynamic>)['id'] == eventId && r['status'] == 'Registered') {
        return Booking(
          id: r['id'] as String,
          ticketTypeName: r['ticketTypeName'] as String,
          ticketId: r['ticketId'] as String?,
        );
      }
    }
    for (final w in await _mine('/api/v1/me/waitlist')) {
      if ((w['event'] as Map<String, dynamic>)['id'] == eventId && w['promotedAt'] == null) {
        return Booking(
          id: w['id'] as String,
          ticketTypeName: w['ticketTypeName'] as String,
          position: w['position'] as int,
        );
      }
    }
    return null;
  });

  Future<void> _idempotentPost(String path, String ticketTypeId, String key) => guard(
    () => _dio.post<dynamic>(
      path,
      data: {'ticketTypeId': ticketTypeId},
      options: Options(headers: {'Idempotency-Key': key}),
    ),
  );

  Future<void> register(String eventId, String ticketTypeId, String key) =>
      _idempotentPost('/api/v1/events/$eventId/registrations', ticketTypeId, key);

  Future<void> joinWaitlist(String eventId, String ticketTypeId, String key) =>
      _idempotentPost('/api/v1/events/$eventId/waitlist', ticketTypeId, key);

  Future<void> cancel(String registrationId) => guard(() => _dio.delete<void>('/api/v1/registrations/$registrationId'));

  Future<void> leaveWaitlist(String entryId) => guard(() => _dio.delete<void>('/api/v1/waitlist/$entryId'));

  /// The caller's tickets with their QR payloads. Every successful load is kept on the phone for use without a
  /// connection.
  Future<TicketList> tickets() async {
    try {
      return await guard(() async {
        final cached = {for (final t in (await _cachedTickets()) ?? <Ticket>[]) t.id: t};
        final tickets = <Ticket>[];
        for (final t in await _mine('/api/v1/me/tickets')) {
          final id = t['id'] as String;
          final event = t['event'] as Map<String, dynamic>;
          final status = t['status'] as String;
          var payload = cached[id]?.qrPayload;
          if (status == 'Cancelled') {
            payload = null;
          } else if (payload == null) {
            final qr = await _dio.get<Map<String, dynamic>>('/api/v1/tickets/$id/qr');
            payload = qr.data!['payload'] as String;
          }
          tickets.add(
            Ticket(
              id: id,
              eventTitle: event['title'] as String,
              typeName: t['ticketTypeName'] as String,
              status: status,
              startsAt: event['startsAt'] as String?,
              endsAt: event['endsAt'] as String?,
              timeZone: event['timeZone'] as String,
              qrPayload: payload,
            ),
          );
        }
        await _store.write(StoreKeys.tickets, jsonEncode([for (final t in tickets) t.toJson()]));
        return TicketList(tickets);
      });
    } on ApiException catch (e) {
      final cached = e.offline ? await _cachedTickets() : null;
      if (cached == null) rethrow;
      return TicketList(cached, offline: true);
    }
  }

  Future<List<Ticket>?> _cachedTickets() async {
    final json = await _store.read(StoreKeys.tickets);
    if (json == null) return null;
    return (jsonDecode(json) as List).cast<Map<String, dynamic>>().map(Ticket.fromJson).toList();
  }
}

final attendeeRepositoryProvider = Provider<AttendeeRepository>(
  (ref) => AttendeeRepository(ref.watch(dioProvider), ref.watch(secureStoreProvider)),
);

class EventFilterController extends Notifier<EventFilter> {
  @override
  EventFilter build() {
    ref.watch(userIdProvider);
    return const EventFilter();
  }

  void set(EventFilter filter) => state = filter;
}

final eventFilterProvider = NotifierProvider<EventFilterController, EventFilter>(EventFilterController.new);

final categoriesProvider = FutureProvider.autoDispose<List<Category>>(
  (ref) => ref.watch(attendeeRepositoryProvider).categories(),
);

/// The pages of the current search loaded so far.
class EventResults extends AsyncNotifier<Paged<EventSummary>> {
  bool _loadingMore = false;

  @override
  Future<Paged<EventSummary>> build() {
    _loadingMore = false;
    return ref.watch(attendeeRepositoryProvider).events(ref.watch(eventFilterProvider));
  }

  Future<void> loadMore() async {
    final current = state.value;
    if (current == null || !current.hasMore || _loadingMore) return;
    _loadingMore = true;
    final filter = ref.read(eventFilterProvider);
    try {
      final next = await ref.read(attendeeRepositoryProvider).events(filter, page: current.page + 1);
      if (filter == ref.read(eventFilterProvider)) {
        state = AsyncData(Paged([...current.items, ...next.items], next.page, next.totalPages, next.totalCount));
      }
    } finally {
      _loadingMore = false;
    }
  }
}

final eventResultsProvider = AsyncNotifierProvider.autoDispose<EventResults, Paged<EventSummary>>(EventResults.new);

final eventDetailProvider = FutureProvider.autoDispose.family<EventDetail, String>(
  (ref, slug) => ref.watch(attendeeRepositoryProvider).event(slug),
);

final bookingProvider = FutureProvider.autoDispose.family<Booking?, String>((ref, eventId) {
  ref.watch(userIdProvider);
  return ref.watch(attendeeRepositoryProvider).booking(eventId);
});

final ticketsProvider = FutureProvider.autoDispose<TicketList>((ref) {
  ref.watch(userIdProvider);
  return ref.watch(attendeeRepositoryProvider).tickets();
});
