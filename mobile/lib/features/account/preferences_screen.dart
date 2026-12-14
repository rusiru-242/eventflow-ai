import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format/format.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import 'account_repository.dart';

const _channelLabels = {'InApp': 'In the app', 'Email': 'E-mail', 'Push': 'Push'};

/// `reservation.held` → `Reservation held`.
String notificationTypeLabel(String type) {
  final words = type.replaceAll(RegExp('[._]'), ' ');
  return words.isEmpty ? words : words[0].toUpperCase() + words.substring(1);
}

class PreferencesScreen extends ConsumerStatefulWidget {
  const PreferencesScreen({super.key});

  @override
  ConsumerState<PreferencesScreen> createState() => _PreferencesScreenState();
}

class _PreferencesScreenState extends ConsumerState<PreferencesScreen> {
  Preferences? _saved;

  Future<void> _set(String channel, String type, bool enabled) async {
    try {
      final next = await ref.read(accountRepositoryProvider).setPreference(channel, type, enabled);
      if (mounted) setState(() => _saved = next);
    } on ApiException catch (e) {
      if (mounted) showMessage(context, e.message);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Notification preferences')),
    body: AsyncView(
      value: ref.watch(preferencesProvider),
      onRefresh: () async {
        setState(() => _saved = null);
        final _ = await ref.refresh(preferencesProvider.future);
      },
      builder: (loaded) {
        final preferences = _saved ?? loaded;
        return PageList(
          children: [
            const Text('Push reaches this app once push delivery is switched on.'),
            for (final type in preferences.types) ...[
              SectionTitle(notificationTypeLabel(type)),
              for (final channel in preferences.channels)
                SwitchListTile(
                  title: Text(_channelLabels[channel] ?? Format.words(channel)),
                  value: preferences.enabled[Preferences.key(channel, type)] ?? false,
                  onChanged: (value) => _set(channel, type, value),
                ),
            ],
          ],
        );
      },
    ),
  );
}
