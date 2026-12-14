import 'package:eventflow_mobile/core/auth/secure_store.dart';
import 'package:eventflow_mobile/core/auth/session.dart';
import 'package:eventflow_mobile/core/format/format.dart';
import 'package:eventflow_mobile/features/approver/approver_repository.dart';
import 'package:eventflow_mobile/features/attendee/attendee_repository.dart';
import 'package:eventflow_mobile/features/auth/auth_repository.dart';
import 'package:eventflow_mobile/features/notifications/notifications.dart';
import 'package:eventflow_mobile/features/organizer/organizer_repository.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import '../support/fake_api.dart';
import '../support/fakes.dart';

void main() {
  late FakeApi api;
  late MemoryStore store;
  late ProviderContainer container;

  Future<void> signIn(String role) =>
      container.read(sessionProvider.notifier).signIn('$role@eventflow.test', 'Passw0rd!x');

  setUp(() async {
    api = FakeApi();
    store = MemoryStore();
    container = ProviderContainer(
      overrides: Harness(api: api, store: store).overrides,
    );
    container.listen(sessionProvider, (_, _) {});
    await pumpEventQueue();
  });
  tearDown(() => container.dispose());

  test('tickets and their QR payloads are still there without a connection', () async {
    await signIn('attendee');
    api.registered = true;
    final repository = container.read(attendeeRepositoryProvider);
    expect((await repository.tickets()).offline, isFalse);

    api.offline = true;
    final saved = await repository.tickets();

    expect(saved.offline, isTrue);
    expect(saved.tickets.single.qrPayload, startsWith('EF1.'));
    expect(store.values[StoreKeys.tickets], contains('EF1.'));
  });

  test('registering sends an idempotency key', () async {
    await signIn('attendee');
    String? key;
    api.overrides['POST /api/v1/events/$eventId/registrations'] = (request) {
      key = request.headers['Idempotency-Key'] as String?;
      return ok();
    };
    await container.read(attendeeRepositoryProvider).register(eventId, 'type-general', newIdempotencyKey());

    expect(key, hasLength(32));
  });

  test('every check-in answer is a scan result', () async {
    await signIn('organizer');
    final repository = container.read(organizerRepositoryProvider);

    expect(await repository.checkIn(eventId, 'EF1.$ticketId.x'), isA<ScanAccepted>());
    expect(await repository.checkIn(eventId, 'EF1.$ticketId.x'), isA<ScanDuplicate>());
    expect(await repository.checkIn(eventId, 'something else'), isA<ScanRejected>());
    api.offline = true;
    expect(await repository.checkIn(eventId, 'EF1.$ticketId.x'), isA<ScanFailed>());
  });

  test('an event without a budget still has an overview', () async {
    await signIn('organizer');
    api.overrides['GET /api/v1/events/$eventId/budget'] = (_) => problem(404, 'not-found', 'No budget.');

    final overview = await container.read(organizerRepositoryProvider).overview(eventId);

    expect(overview.budget, isNull);
    expect(overview.approval?.status, 'Pending');
  });

  test('decisions need a comment unless approving, and overrides always do', () {
    expect(commentProblem(DecisionKind.approve, '', override: false), isNull);
    expect(commentProblem(DecisionKind.reject, '  ', override: false), isNotNull);
    expect(commentProblem(DecisionKind.requestChanges, '', override: false), isNotNull);
    expect(commentProblem(DecisionKind.approve, '', override: true), isNotNull);
    expect(commentProblem(DecisionKind.reject, 'Too expensive', override: false), isNull);
    expect(commentProblem(DecisionKind.reject, 'x' * 2001, override: false), isNotNull);
  });

  test('web links of notifications open the matching screen', () {
    expect(mobileRouteFor('/app/tickets'), '/tickets');
    expect(mobileRouteFor('/organizer/events/$eventId/budget'), '/events/$eventId');
    expect(mobileRouteFor('/admin/approvals/$approvalId'), '/approvals');
    expect(mobileRouteFor('/admin/users'), isNull);
    expect(mobileRouteFor(null), isNull);
  });

  test('e-mail links are read from the whole pasted link', () {
    expect(EmailLink.parse('https://app.example.com/reset-password?userId=abc&token=t%2Bk'), isNotNull);
    expect(EmailLink.parse('not a link'), isNull);
  });

  test('times are shown in the event time zone and money keeps its decimals', () {
    expect(Format.dateTime('2027-02-10T03:30:00Z', 'Asia/Colombo'), 'Wed, 10 Feb 2027, 09:00 (GMT+5:30)');
    expect(Format.money('1234567.5', 'LKR'), 'LKR 1,234,567.50');
    expect(Format.words('ChangesRequested'), 'Changes requested');
  });
}
