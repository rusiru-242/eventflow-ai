import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format/format.dart';
import '../../shared/widgets/states.dart';
import 'approver_repository.dart';

class ApprovalsScreen extends ConsumerWidget {
  const ApprovalsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => AsyncView(
    value: ref.watch(approvalInboxProvider),
    onRefresh: () => ref.refresh(approvalInboxProvider.future),
    isEmpty: (page) => page.items.isEmpty,
    empty: const MessageView(
      icon: Icons.fact_check_outlined,
      title: 'Nothing waiting',
      message: 'Requests assigned to your role appear here.',
    ),
    builder: (page) => PageList(
      children: [
        for (final request in page.items)
          Card(
            child: ListTile(
              contentPadding: const EdgeInsets.all(12),
              title: Text(request.eventTitle, style: Theme.of(context).textTheme.titleMedium),
              subtitle: Text(
                [
                  request.organizerName,
                  if (request.budgetPlanned != null)
                    Format.money(request.budgetPlanned!, request.currency ?? '')
                  else
                    'No budget',
                  '${request.approvals} of ${request.minApprovals} approvals · ${Format.ago(request.requestedAt)}',
                ].join('\n'),
              ),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => context.push('/approvals/${request.id}'),
            ),
          ),
      ],
    ),
  );
}
