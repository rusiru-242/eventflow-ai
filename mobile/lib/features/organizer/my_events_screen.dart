import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format/format.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'organizer_repository.dart';

class MyEventsScreen extends ConsumerWidget {
  const MyEventsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => AsyncView(
    value: ref.watch(myEventsProvider),
    onRefresh: () => ref.refresh(myEventsProvider.future),
    isEmpty: (page) => page.items.isEmpty,
    empty: const MessageView(
      icon: Icons.event_outlined,
      title: 'No events yet',
      message: 'Create and plan events in the web app; follow and run them here.',
    ),
    builder: (page) => PageList(
      children: [
        for (final event in page.items)
          Card(
            child: ListTile(
              contentPadding: const EdgeInsets.all(12),
              title: Text(event.title, style: Theme.of(context).textTheme.titleMedium),
              subtitle: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(Format.range(event.startsAt, event.endsAt, event.timeZone)),
                  const SizedBox(height: 4),
                  StatusChip(event.status),
                ],
              ),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => context.push('/events/${event.id}'),
            ),
          ),
        if (page.hasMore) Text('Showing the ${page.items.length} most recently changed of ${page.totalCount}.'),
      ],
    ),
  );
}
