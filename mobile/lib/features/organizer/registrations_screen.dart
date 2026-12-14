import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format/format.dart';
import '../../shared/models.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'organizer_repository.dart';

final _attendeesProvider = FutureProvider.autoDispose.family<Paged<Attendee>, ({String eventId, String query})>(
  (ref, search) => ref.watch(organizerRepositoryProvider).attendees(search.eventId, query: search.query),
);

/// Who registered and who has arrived. E-mail addresses are not shown on the phone.
class RegistrationsScreen extends ConsumerStatefulWidget {
  const RegistrationsScreen({super.key, required this.eventId});

  final String eventId;

  @override
  ConsumerState<RegistrationsScreen> createState() => _RegistrationsScreenState();
}

class _RegistrationsScreenState extends ConsumerState<RegistrationsScreen> {
  String _query = '';
  Timer? _debounce;

  @override
  void dispose() {
    _debounce?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final provider = _attendeesProvider((eventId: widget.eventId, query: _query));
    return Scaffold(
      appBar: AppBar(title: const Text('Registrations')),
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
            child: TextField(
              decoration: const InputDecoration(labelText: 'Search by name', prefixIcon: Icon(Icons.search)),
              onChanged: (value) {
                _debounce?.cancel();
                _debounce = Timer(const Duration(milliseconds: 350), () => setState(() => _query = value));
              },
            ),
          ),
          Expanded(
            child: AsyncView(
              value: ref.watch(provider),
              onRefresh: () => ref.refresh(provider.future),
              isEmpty: (page) => page.items.isEmpty,
              empty: const MessageView(icon: Icons.people_outline, title: 'No registrations'),
              builder: (page) => PageList(
                children: [
                  Text('${page.totalCount} registrations'),
                  for (final a in page.items)
                    Card(
                      child: ListTile(
                        title: Text(a.name),
                        subtitle: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(a.ticketTypeName),
                            const SizedBox(height: 4),
                            if (a.checkedInAt != null)
                              StatusChip('Valid', label: 'Checked in ${Format.ago(a.checkedInAt!)}')
                            else
                              StatusChip(a.status),
                          ],
                        ),
                      ),
                    ),
                  if (page.hasMore) const Text('Search by name to find the others.'),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
