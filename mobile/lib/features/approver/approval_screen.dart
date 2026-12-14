import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/me.dart';
import '../../core/auth/session.dart';
import '../../core/format/format.dart';
import '../../shared/widgets/readiness_list.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'approver_repository.dart';
import 'decision_dialog.dart';

class ApprovalScreen extends ConsumerWidget {
  const ApprovalScreen({super.key, required this.approvalId});

  final String approvalId;

  Future<void> _decide(BuildContext context, WidgetRef ref, DecisionKind kind, {bool override = false}) async {
    final repository = ref.read(approverRepositoryProvider);
    final done = await showDialog<bool>(
      context: context,
      builder: (_) => DecisionDialog(
        kind: kind,
        isOverride: override,
        onSubmit: (kind, comment) => repository.decide(approvalId, kind, comment, override: override),
      ),
    );
    if (done != true || !context.mounted) return;
    showMessage(context, 'Decision recorded.');
    ref.invalidate(approvalDetailProvider(approvalId));
    ref.invalidate(approvalInboxProvider);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final me = ref.watch(meProvider);
    final canDecide = me?.can(Permissions.approvalsDecide) ?? false;
    final canOverride = me?.can(Permissions.approvalsOverride) ?? false;
    return Scaffold(
      appBar: AppBar(title: const Text('Approval request')),
      body: AsyncView(
        value: ref.watch(approvalDetailProvider(approvalId)),
        onRefresh: () => ref.refresh(approvalDetailProvider(approvalId).future),
        builder: (detail) {
          final request = detail.request;
          final event = detail.event;
          final zone = event['timeZone'] as String;
          final budget = detail.budget;
          final reservation = detail.reservation;
          final currency = budget?['currency'] as String? ?? '';
          final pending = request.status == 'Pending';
          final readiness = ref.watch(approvalReadinessProvider(request.eventId));
          final theme = Theme.of(context);
          return PageList(
            children: [
              Semantics(header: true, child: Text(request.eventTitle, style: theme.textTheme.headlineSmall)),
              const SizedBox(height: 4),
              Align(alignment: Alignment.centerLeft, child: StatusChip(request.status)),
              const SizedBox(height: 12),
              Text(
                '${request.approvals} of ${request.minApprovals} approvals from ${Format.words(request.requiredRole)}',
              ),
              const SizedBox(height: 4),
              LinearProgressIndicator(
                value: request.minApprovals == 0 ? 0 : (request.approvals / request.minApprovals).clamp(0, 1),
                minHeight: 8,
                semanticsLabel: 'Approvals received',
              ),
              const SectionTitle('Summary'),
              Fact('Organizer', request.organizerName),
              Fact('Category', event['categoryName'] as String),
              Fact('When', Format.range(event['startsAt'] as String?, event['endsAt'] as String?, zone)),
              Fact('Expected attendance', '${event['expectedAttendance'] ?? 'Not given'}'),
              Fact('Policy', request.policyName),
              const SectionTitle('Budget'),
              if (budget == null)
                const Text('No budget.')
              else ...[
                Fact('Planned', Format.money(budget['planned'] as String, currency)),
                Fact('Limit', Format.money(budget['totalLimit'] as String, currency)),
                for (final item in (budget['items'] as List).cast<Map<String, dynamic>>())
                  Fact(
                    '${item['category']} · ${item['description']}',
                    Format.money(item['amount'] as String, currency),
                  ),
                for (final rule in detail.rules)
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    title: Text(rule.name),
                    subtitle: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(rule.message),
                        StatusChip(
                          rule.severity,
                          label: rule.passed ? 'Passed' : (rule.severity == 'Blocking' ? 'Blocking' : 'Warning'),
                          tone: rule.passed ? Tone.success : (rule.severity == 'Blocking' ? Tone.danger : Tone.warning),
                        ),
                      ],
                    ),
                  ),
              ],
              const SectionTitle('Venue and equipment'),
              if (reservation == null)
                const Text('No venue reservation.')
              else
                Fact(reservation['venueName'] as String, Format.words(reservation['status'] as String)),
              for (final a in detail.allocations)
                Fact('${a['equipmentName']} × ${a['quantity']}', Format.words(a['status'] as String)),
              const SectionTitle('Readiness'),
              readiness.when(
                loading: () => const LoadingView(),
                error: (e, _) =>
                    ErrorView(error: e, onRetry: () => ref.invalidate(approvalReadinessProvider(request.eventId))),
                data: ReadinessList.new,
              ),
              const SectionTitle('Decisions'),
              if (detail.decisions.isEmpty) const Text('No decisions yet.'),
              for (final d in detail.decisions)
                Fact(
                  '${d.approverName}${d.isOverride ? ' (override)' : ''} · ${Format.ago(d.decidedAt)}',
                  [Format.words(d.decision), ?d.comment].join(' — '),
                ),
              if (pending && (canDecide || canOverride)) ...[
                const SizedBox(height: 16),
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    if (canDecide) ...[
                      FilledButton(
                        onPressed: () => _decide(context, ref, DecisionKind.approve),
                        child: const Text('Approve'),
                      ),
                      OutlinedButton(
                        onPressed: () => _decide(context, ref, DecisionKind.requestChanges),
                        child: const Text('Request changes'),
                      ),
                      OutlinedButton(
                        onPressed: () => _decide(context, ref, DecisionKind.reject),
                        child: const Text('Reject'),
                      ),
                    ],
                    if (canOverride)
                      TextButton(
                        onPressed: () => _decide(context, ref, DecisionKind.approve, override: true),
                        child: const Text('Override'),
                      ),
                  ],
                ),
              ],
            ],
          );
        },
      ),
    );
  }
}
