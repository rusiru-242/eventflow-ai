import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format/format.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import 'attendee_repository.dart';

const _dateChoices = {null: 'Any date', 7: 'Next 7 days', 30: 'Next 30 days'};

class DiscoverScreen extends ConsumerStatefulWidget {
  const DiscoverScreen({super.key});

  @override
  ConsumerState<DiscoverScreen> createState() => _DiscoverScreenState();
}

class _DiscoverScreenState extends ConsumerState<DiscoverScreen> {
  late final _search = TextEditingController(text: ref.read(eventFilterProvider).query);
  Timer? _debounce;

  @override
  void dispose() {
    _debounce?.cancel();
    _search.dispose();
    super.dispose();
  }

  void _set(EventFilter filter) => ref.read(eventFilterProvider.notifier).set(filter);

  @override
  Widget build(BuildContext context) {
    final filter = ref.watch(eventFilterProvider);
    final categories = ref.watch(categoriesProvider).value ?? const <Category>[];
    final results = ref.watch(eventResultsProvider);

    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: TextField(
            controller: _search,
            textInputAction: TextInputAction.search,
            decoration: const InputDecoration(labelText: 'Search events', prefixIcon: Icon(Icons.search)),
            onChanged: (value) {
              _debounce?.cancel();
              _debounce = Timer(const Duration(milliseconds: 350), () {
                _set(ref.read(eventFilterProvider).copyWith(query: value));
              });
            },
          ),
        ),
        SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: Row(
            children: [
              PopupMenuButton<String>(
                tooltip: 'Filter by category',
                onSelected: (slug) => _set(filter.copyWith(category: () => slug.isEmpty ? null : slug)),
                itemBuilder: (_) => [
                  const PopupMenuItem(value: '', child: Text('All categories')),
                  for (final c in categories) PopupMenuItem(value: c.slug, child: Text(c.name)),
                ],
                child: Padding(
                  padding: const EdgeInsets.symmetric(vertical: 4),
                  child: Chip(
                    avatar: const Icon(Icons.category_outlined),
                    label: Text(
                      categories.where((c) => c.slug == filter.category).firstOrNull?.name ?? 'All categories',
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 8),
              for (final choice in _dateChoices.entries)
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: ChoiceChip(
                    label: Text(choice.value),
                    selected: filter.days == choice.key,
                    onSelected: (_) => _set(filter.copyWith(days: () => choice.key)),
                  ),
                ),
            ],
          ),
        ),
        Expanded(
          child: AsyncView(
            value: results,
            onRefresh: () => ref.refresh(eventResultsProvider.future),
            isEmpty: (page) => page.items.isEmpty,
            empty: const MessageView(
              icon: Icons.event_busy_outlined,
              title: 'No events found',
              message: 'Try another search or fewer filters.',
            ),
            builder: (page) => PageList(
              children: [
                for (final event in page.items) _EventCard(event),
                if (page.hasMore)
                  OutlinedButton(
                    onPressed: () async {
                      try {
                        await ref.read(eventResultsProvider.notifier).loadMore();
                      } on ApiException catch (e) {
                        if (context.mounted) showMessage(context, e.message);
                      }
                    },
                    child: const Text('Load more'),
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

class _EventCard extends StatelessWidget {
  const _EventCard(this.event);

  final EventSummary event;

  @override
  Widget build(BuildContext context) {
    final price = event.priceFrom == null
        ? null
        : (double.tryParse(event.priceFrom!) == 0
              ? 'Free'
              : 'From ${Format.money(event.priceFrom!, event.currency ?? '')}');
    final facts = [
      Format.range(event.startsAt, event.endsAt, event.timeZone),
      ?event.venueCity,
      ?price,
      if (event.seatsRemaining == 0) 'Sold out',
    ];
    return Card(
      child: ListTile(
        contentPadding: const EdgeInsets.all(12),
        title: Text(event.title, style: Theme.of(context).textTheme.titleMedium),
        subtitle: Text('${event.categoryName}\n${facts.join('\n')}'),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => context.push('/discover/${Uri.encodeComponent(event.slug)}'),
      ),
    );
  }
}
