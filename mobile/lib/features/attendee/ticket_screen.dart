import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:qr_flutter/qr_flutter.dart';
import 'package:screen_brightness/screen_brightness.dart';

import '../../core/format/format.dart';
import '../../shared/widgets/states.dart';
import '../../shared/widgets/status_chip.dart';
import 'attendee_repository.dart';

/// Turns the screen up while a ticket is shown, so door scanners can read it.
abstract interface class BrightnessControl {
  Future<void> boost();
  Future<void> restore();
}

class ScreenBrightnessControl implements BrightnessControl {
  const ScreenBrightnessControl();

  // Brightness is a nicety: a device that refuses must still show the ticket.
  @override
  Future<void> boost() async {
    try {
      await ScreenBrightness.instance.setApplicationScreenBrightness(1);
    } on Exception {
      return;
    }
  }

  @override
  Future<void> restore() async {
    try {
      await ScreenBrightness.instance.resetApplicationScreenBrightness();
    } on Exception {
      return;
    }
  }
}

final brightnessControlProvider = Provider<BrightnessControl>((ref) => const ScreenBrightnessControl());

class TicketScreen extends ConsumerStatefulWidget {
  const TicketScreen({super.key, required this.ticketId});

  final String ticketId;

  @override
  ConsumerState<TicketScreen> createState() => _TicketScreenState();
}

class _TicketScreenState extends ConsumerState<TicketScreen> {
  late final BrightnessControl _brightness = ref.read(brightnessControlProvider);

  @override
  void initState() {
    super.initState();
    unawaited(_brightness.boost());
  }

  @override
  void dispose() {
    unawaited(_brightness.restore());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Ticket')),
    body: AsyncView(
      value: ref.watch(ticketsProvider),
      onRefresh: () => ref.refresh(ticketsProvider.future),
      builder: (list) {
        final ticket = list.tickets.where((t) => t.id == widget.ticketId).firstOrNull;
        if (ticket == null) {
          return const MessageView(icon: Icons.confirmation_number_outlined, title: 'Ticket not found');
        }
        final theme = Theme.of(context);
        final usable = ticket.status == 'Valid' && ticket.qrPayload != null;
        return PageList(
          children: [
            Text(ticket.eventTitle, style: theme.textTheme.titleLarge, textAlign: TextAlign.center),
            Text(ticket.typeName, textAlign: TextAlign.center),
            Text(Format.range(ticket.startsAt, ticket.endsAt, ticket.timeZone), textAlign: TextAlign.center),
            const SizedBox(height: 8),
            Center(child: StatusChip(ticket.status)),
            const SizedBox(height: 16),
            if (usable)
              Center(
                // Black on white in both themes: scanners need the contrast.
                child: Container(
                  color: Colors.white,
                  padding: const EdgeInsets.all(12),
                  child: QrImageView(
                    data: ticket.qrPayload!,
                    size: 260,
                    backgroundColor: Colors.white,
                    semanticsLabel: 'QR code of your ticket. Show it at the entrance.',
                  ),
                ),
              )
            else
              Text(
                ticket.status == 'Used' ? 'This ticket has been checked in.' : 'This ticket cannot be used.',
                textAlign: TextAlign.center,
              ),
            if (list.offline) ...[
              const SizedBox(height: 12),
              const Text('Offline: saved copy. The door check is still done live.', textAlign: TextAlign.center),
            ],
          ],
        );
      },
    ),
  );
}
