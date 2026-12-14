import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format/format.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'attendee_repository.dart';

class TicketsScreen extends ConsumerWidget {
  const TicketsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => AsyncView(
    value: ref.watch(ticketsProvider),
    onRefresh: () => ref.refresh(ticketsProvider.future),
    isEmpty: (list) => list.tickets.isEmpty,
    empty: MessageView(
      icon: Icons.confirmation_number_outlined,
      title: 'No tickets yet',
      message: 'Tickets appear here after you register for an event.',
      action: FilledButton(onPressed: () => context.go('/discover'), child: const Text('Find events')),
    ),
    builder: (list) => PageList(
      children: [
        if (list.offline)
          const Card(
            child: ListTile(
              leading: Icon(Icons.cloud_off_outlined),
              title: Text('Offline: showing the tickets saved on this phone.'),
            ),
          ),
        for (final ticket in list.tickets)
          Card(
            child: ListTile(
              contentPadding: const EdgeInsets.all(12),
              title: Text(ticket.eventTitle, style: Theme.of(context).textTheme.titleMedium),
              subtitle: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('${ticket.typeName}\n${Format.range(ticket.startsAt, ticket.endsAt, ticket.timeZone)}'),
                  const SizedBox(height: 4),
                  StatusChip(ticket.status),
                ],
              ),
              trailing: const Icon(Icons.qr_code_2),
              onTap: () => context.push('/tickets/${ticket.id}'),
            ),
          ),
      ],
    ),
  );
}
