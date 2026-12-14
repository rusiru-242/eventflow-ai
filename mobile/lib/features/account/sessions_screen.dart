import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/auth/session.dart';
import '../../core/format/format.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import 'account_repository.dart';

/// Signing out here or everywhere, and the phones registered for push. (The API has no list of login sessions.)
class SessionsScreen extends ConsumerWidget {
  const SessionsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      appBar: AppBar(title: const Text('Sessions and devices')),
      body: AsyncView(
        value: ref.watch(devicesProvider),
        onRefresh: () => ref.refresh(devicesProvider.future),
        builder: (devices) => PageList(
          children: [
            const SectionTitle('Phones receiving push notifications'),
            if (devices.isEmpty) const Text('No phone is registered. Push delivery is not switched on yet.'),
            for (final device in devices)
              Card(
                child: ListTile(
                  leading: const Icon(Icons.smartphone),
                  title: Text('${device.platform}${device.currentSession ? ' (this phone)' : ''}'),
                  subtitle: Text('Last seen ${Format.ago(device.lastSeenAt)}'),
                  trailing: IconButton(
                    tooltip: 'Stop notifications to this phone',
                    icon: const Icon(Icons.delete_outline),
                    onPressed: () async {
                      try {
                        await ref.read(accountRepositoryProvider).removeDevice(device.id);
                      } on ApiException catch (e) {
                        if (context.mounted) showMessage(context, e.message);
                      }
                      ref.invalidate(devicesProvider);
                    },
                  ),
                ),
              ),
            const SectionTitle('Sessions'),
            OutlinedButton(
              onPressed: () => ref.read(sessionProvider.notifier).signOut(),
              child: const Text('Sign out of this phone'),
            ),
            const SizedBox(height: 8),
            FilledButton(
              onPressed: () async {
                final session = ref.read(sessionProvider.notifier);
                final sure = await confirm(
                  context,
                  title: 'Sign out everywhere?',
                  body: 'Every phone and browser signed in to your account will have to sign in again.',
                  action: 'Sign out everywhere',
                );
                if (sure) await session.signOut(everywhere: true);
              },
              child: const Text('Sign out everywhere'),
            ),
          ],
        ),
      ),
    );
  }
}
