import 'package:flutter/material.dart';

import '../../core/format/format.dart';
import '../../core/theme/app_tokens.dart';

enum Tone { neutral, info, progress, ai, success, warning, danger }

/// The web's status → tone mapping (frontend/src/lib/statuses.ts).
Tone toneOf(String status) => switch (status) {
  'Submitted' || 'Validated' => Tone.info,
  'Scheduled' || 'Executed' || 'Locked' => Tone.progress,
  'Planning' || 'ProposalReady' => Tone.ai,
  'Approved' || 'Published' || 'Confirmed' || 'Registered' || 'Valid' => Tone.success,
  'UnderReview' || 'ChangesRequested' || 'Pending' || 'Held' => Tone.warning,
  'PlanningFailed' || 'Rejected' => Tone.danger,
  _ => Tone.neutral,
};

/// A status as icon + text on its tone: never colour alone.
class StatusChip extends StatelessWidget {
  const StatusChip(this.status, {super.key, this.label, this.tone});

  final String status;
  final String? label;
  final Tone? tone;

  @override
  Widget build(BuildContext context) {
    final p = AppPalette.of(context);
    final (background, foreground, icon) = switch (tone ?? toneOf(status)) {
      Tone.neutral => (p.statusNeutral, p.statusNeutralForeground, Icons.circle_outlined),
      Tone.info => (p.statusInfo, p.statusInfoForeground, Icons.info_outline),
      Tone.progress => (p.statusProgress, p.statusProgressForeground, Icons.circle),
      Tone.ai => (p.statusAi, p.statusAiForeground, Icons.auto_awesome_outlined),
      Tone.success => (p.statusSuccess, p.statusSuccessForeground, Icons.check_circle_outline),
      Tone.warning => (p.statusWarning, p.statusWarningForeground, Icons.warning_amber_outlined),
      Tone.danger => (p.statusDanger, p.statusDangerForeground, Icons.cancel_outlined),
    };
    return DecoratedBox(
      decoration: BoxDecoration(color: background, borderRadius: BorderRadius.circular(999)),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 16, color: foreground),
            const SizedBox(width: 4),
            Flexible(
              child: Text(
                label ?? Format.words(status),
                style: Theme.of(context).textTheme.labelMedium?.copyWith(color: foreground),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
