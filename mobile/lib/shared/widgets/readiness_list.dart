import 'package:flutter/material.dart';

import '../../core/format/format.dart';
import '../../core/theme/app_tokens.dart';
import '../../features/organizer/organizer_repository.dart';

/// The readiness checklist. Times arrive as separate UTC fields and are shown in the event's time zone.
class ReadinessList extends StatelessWidget {
  const ReadinessList(this.readiness, {super.key});

  final Readiness readiness;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final zone = readiness.timeZone;
    return Column(
      children: [
        for (final item in readiness.items)
          MergeSemantics(
            child: ListTile(
              contentPadding: EdgeInsets.zero,
              leading: Icon(
                item.ok ? Icons.check_circle : Icons.radio_button_unchecked,
                color: item.ok ? palette.statusSuccessForeground : palette.mutedForeground,
                semanticLabel: item.ok ? 'Done' : 'To do',
              ),
              title: Text(item.label),
              subtitle: Text(
                [
                  if (item.startsAt != null) Format.range(item.startsAt, item.endsAt, zone) else item.detail,
                  if (item.expiresAt != null) 'Hold expires ${Format.dateTime(item.expiresAt!, zone)}',
                ].join('\n'),
              ),
            ),
          ),
      ],
    );
  }
}
