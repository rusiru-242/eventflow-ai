import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/auth/me.dart';
import '../../core/auth/session.dart';
import '../../core/format/format.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'attendee_repository.dart';

/// One public event: details, ticket types and the caller's registration.
class EventScreen extends ConsumerStatefulWidget {
  const EventScreen({super.key, required this.slug});

  final String slug;

  @override
  ConsumerState<EventScreen> createState() => _EventScreenState();
}

class _EventScreenState extends ConsumerState<EventScreen> {
  bool _busy = false;

  /// One key per ticket type until the API answers, so a retry after a lost response registers once.
  final Map<String, String> _keys = {};

  Future<void> _run(String eventId, Future<void> Function() action, String success) async {
    setState(() => _busy = true);
    var message = success;
    try {
      await action();
      _keys.clear();
    } on ApiException catch (e) {
      message = e.message;
      if (!e.offline) _keys.clear();
    }
    if (!mounted) return;
    setState(() => _busy = false);
    ref.invalidate(bookingProvider(eventId));
    ref.invalidate(eventDetailProvider(widget.slug));
    ref.invalidate(ticketsProvider);
    showMessage(context, message);
  }

  @override
  Widget build(BuildContext context) {
    final event = ref.watch(eventDetailProvider(widget.slug));
    return Scaffold(
      appBar: AppBar(title: const Text('Event')),
      body: AsyncView(
        value: event,
        onRefresh: () => ref.refresh(eventDetailProvider(widget.slug).future),
        builder: _content,
      ),
    );
  }

  Widget _content(EventDetail event) {
    final theme = Theme.of(context);
    final canRegister = ref.watch(meProvider)?.can(Permissions.registrationsCreate) ?? false;
    final booking = ref.watch(bookingProvider(event.id));
    final repository = ref.read(attendeeRepositoryProvider);

    return PageList(
      children: [
        Semantics(header: true, child: Text(event.title, style: theme.textTheme.headlineSmall)),
        const SizedBox(height: 8),
        Fact('When', Format.range(event.startsAt, event.endsAt, event.timeZone)),
        if (event.venueCity != null) Fact('Where', event.venueCity!),
        Fact('Category', event.categoryName),
        if (event.description.isNotEmpty) Text(event.description),
        if (booking.value != null) _bookingCard(event, booking.value!),
        if (booking.hasError)
          ErrorView(error: booking.error!, onRetry: () => ref.invalidate(bookingProvider(event.id))),
        const SectionTitle('Tickets'),
        if (event.ticketTypes.isEmpty) const Text('No tickets are on sale.'),
        for (final type in event.ticketTypes)
          Card(
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(type.name, style: theme.textTheme.titleMedium),
                  Text(double.tryParse(type.price) == 0 ? 'Free' : Format.money(type.price, type.currency)),
                  Text(type.soldOut ? 'Sold out' : (type.salesOpen ? '${type.remaining} left' : 'Not on sale now')),
                  if (canRegister && booking.hasValue && booking.value == null && type.salesOpen) ...[
                    const SizedBox(height: 8),
                    FilledButton(
                      onPressed: _busy
                          ? null
                          : () {
                              final key = _keys.putIfAbsent(type.id, newIdempotencyKey);
                              _run(
                                event.id,
                                () => type.soldOut
                                    ? repository.joinWaitlist(event.id, type.id, key)
                                    : repository.register(event.id, type.id, key),
                                type.soldOut ? 'You are on the waitlist.' : 'You are registered.',
                              );
                            },
                      child: Text(type.soldOut ? 'Join waitlist' : 'Register'),
                    ),
                  ],
                ],
              ),
            ),
          ),
      ],
    );
  }

  Widget _bookingCard(EventDetail event, Booking booking) {
    final repository = ref.read(attendeeRepositoryProvider);
    final waiting = booking.position != null;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            StatusChip(
              waiting ? 'Pending' : 'Registered',
              label: waiting ? 'Waitlist position ${booking.position}' : 'You are registered',
            ),
            const SizedBox(height: 4),
            Text(booking.ticketTypeName),
            Wrap(
              spacing: 8,
              children: [
                if (booking.ticketId != null)
                  FilledButton(
                    onPressed: () => context.push('/tickets/${booking.ticketId}'),
                    child: const Text('Show ticket'),
                  ),
                OutlinedButton(
                  onPressed: _busy
                      ? null
                      : () async {
                          final sure = await confirm(
                            context,
                            title: waiting ? 'Leave the waitlist?' : 'Cancel your registration?',
                            body: waiting
                                ? 'You will lose your place.'
                                : 'Your ticket will stop working and the seat goes to someone else.',
                            action: waiting ? 'Leave waitlist' : 'Cancel registration',
                          );
                          if (!sure || !mounted) return;
                          await _run(
                            event.id,
                            () => waiting ? repository.leaveWaitlist(booking.id) : repository.cancel(booking.id),
                            waiting ? 'You left the waitlist.' : 'Registration cancelled.',
                          );
                        },
                  child: Text(waiting ? 'Leave waitlist' : 'Cancel registration'),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
