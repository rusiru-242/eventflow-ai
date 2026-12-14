import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format/format.dart';
import '../../core/theme/app_tokens.dart';
import 'organizer_repository.dart';
import 'scan_source.dart';

/// Door check-in. One code is judged at a time; the result stays until "Scan next", so the camera cannot check the
/// same ticket twice while it is still in view.
class ScannerScreen extends ConsumerStatefulWidget {
  const ScannerScreen({super.key, required this.eventId});

  final String eventId;

  @override
  ConsumerState<ScannerScreen> createState() => _ScannerScreenState();
}

class _ScannerScreenState extends ConsumerState<ScannerScreen> {
  bool _checking = false;
  ScanResult? _result;

  Future<void> _onCode(String code) async {
    if (_checking || _result != null) return;
    setState(() => _checking = true);
    final result = await ref.read(organizerRepositoryProvider).checkIn(widget.eventId, code);
    if (!mounted) return;
    unawaited(result is ScanAccepted ? HapticFeedback.mediumImpact() : HapticFeedback.vibrate());
    setState(() {
      _checking = false;
      _result = result;
    });
    ref.invalidate(eventOverviewProvider(widget.eventId));
  }

  @override
  Widget build(BuildContext context) {
    final result = _result;
    return Scaffold(
      appBar: AppBar(title: const Text('Check in')),
      body: SafeArea(
        child: Column(
          children: [
            Expanded(child: ref.watch(scanSourceProvider)(context, _onCode)),
            // Scrolls so that large text never overflows the screen.
            ConstrainedBox(
              constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * 0.45),
              child: SingleChildScrollView(
                padding: const EdgeInsets.all(16),
                child: SizedBox(
                  width: double.infinity,
                  child: _checking
                      ? const Center(child: CircularProgressIndicator(semanticsLabel: 'Checking the ticket'))
                      : result == null
                      ? const Text('Point the camera at the attendee\'s QR code.', textAlign: TextAlign.center)
                      : Column(
                          children: [
                            ScanResultCard(result),
                            const SizedBox(height: 12),
                            FilledButton(
                              onPressed: () => setState(() => _result = null),
                              child: const Text('Scan next'),
                            ),
                          ],
                        ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class ScanResultCard extends StatelessWidget {
  const ScanResultCard(this.result, {super.key});

  final ScanResult result;

  @override
  Widget build(BuildContext context) {
    final p = AppPalette.of(context);
    final theme = Theme.of(context);
    final (icon, title, detail, background, foreground) = switch (result) {
      ScanAccepted(:final name, :final ticketTypeName) => (
        Icons.check_circle,
        'Checked in',
        '$name · $ticketTypeName',
        p.statusSuccess,
        p.statusSuccessForeground,
      ),
      ScanDuplicate(:final checkedInAt) => (
        Icons.warning_amber,
        'Already checked in',
        checkedInAt == null ? '' : 'Checked in ${Format.ago(checkedInAt)}.',
        p.statusWarning,
        p.statusWarningForeground,
      ),
      ScanRejected(:final reason) => (
        Icons.cancel,
        'Not a valid ticket',
        reason,
        p.statusDanger,
        p.statusDangerForeground,
      ),
      ScanFailed(:final reason) => (
        Icons.error_outline,
        'Could not check the ticket',
        reason,
        p.statusNeutral,
        p.statusNeutralForeground,
      ),
    };
    return Semantics(
      liveRegion: true,
      child: MergeSemantics(
        child: Card(
          color: background,
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              children: [
                Icon(icon, color: foreground, size: 40),
                Text(
                  title,
                  style: theme.textTheme.titleLarge?.copyWith(color: foreground),
                  textAlign: TextAlign.center,
                ),
                if (detail.isNotEmpty)
                  Text(
                    detail,
                    style: theme.textTheme.bodyLarge?.copyWith(color: foreground),
                    textAlign: TextAlign.center,
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
