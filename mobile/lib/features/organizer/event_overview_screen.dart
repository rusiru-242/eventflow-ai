import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/auth/me.dart';
import '../../core/auth/session.dart';
import '../../core/format/format.dart';
import '../../shared/widgets/readiness_list.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'organizer_repository.dart';

class EventOverviewScreen extends ConsumerWidget {
  const EventOverviewScreen({super.key, required this.eventId});

  final String eventId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final me = ref.watch(meProvider);
    final canScan = (me?.can(Permissions.checkinOwn) ?? false) || (me?.can(Permissions.checkinAny) ?? false);
    return Scaffold(
      appBar: AppBar(title: const Text('Event overview')),
      body: AsyncView(
        value: ref.watch(eventOverviewProvider(eventId)),
        onRefresh: () => ref.refresh(eventOverviewProvider(eventId).future),
        builder: (o) {
          final event = o.event;
          final budget = o.budget;
          return PageList(
            children: [
              Semantics(header: true, child: Text(event.title, style: Theme.of(context).textTheme.headlineSmall)),
              const SizedBox(height: 4),
              Align(alignment: Alignment.centerLeft, child: StatusChip(event.status)),
              const SizedBox(height: 12),
              Fact('When', Format.range(event.startsAt, event.endsAt, event.timeZone)),
              Fact('Registrations', '${o.registered}'),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  if (canScan)
                    FilledButton.icon(
                      onPressed: () => context.push('/events/$eventId/scan'),
                      icon: const Icon(Icons.qr_code_scanner),
                      label: const Text('Check in tickets'),
                    ),
                  OutlinedButton.icon(
                    onPressed: () => context.push('/events/$eventId/registrations'),
                    icon: const Icon(Icons.people_outline),
                    label: const Text('Registrations'),
                  ),
                ],
              ),
              const SectionTitle('Approval'),
              if (o.approval == null)
                const Text('Not submitted for approval.')
              else ...[
                Align(alignment: Alignment.centerLeft, child: StatusChip(o.approval!.status)),
                Text('${o.approval!.approvals} of ${o.approval!.minApprovals} approvals'),
              ],
              const SectionTitle('Budget'),
              if (budget == null)
                const Text('No budget yet.')
              else ...[
                Fact('Planned', Format.money(budget.planned, budget.currency)),
                Fact('Limit', Format.money(budget.totalLimit, budget.currency)),
                Fact('Spent', Format.money(budget.actual, budget.currency)),
              ],
              const SectionTitle('Readiness'),
              ReadinessList(o.readiness),
            ],
          );
        },
      ),
    );
  }
}
