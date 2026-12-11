import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../shared/widgets/error_view.dart';
import '../data/ping_repository.dart';

class HomeScreen extends ConsumerWidget {
  const HomeScreen({super.key});

  static const String path = '/';

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final ping = ref.watch(pingProvider);
    final textTheme = Theme.of(context).textTheme;

    return Scaffold(
      body: SafeArea(
        child: Center(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text('EventFlow AI', style: textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.bold)),
                const SizedBox(height: 24),
                ping.when(
                  skipLoadingOnRefresh: false,
                  loading: () => const Column(
                    key: Key('ping-loading'),
                    mainAxisSize: MainAxisSize.min,
                    children: [CircularProgressIndicator(), SizedBox(height: 12), Text('Contacting the API…')],
                  ),
                  error: (error, _) => ErrorView(
                    key: const Key('ping-error'),
                    message: 'API unavailable: $error',
                    onRetry: () => ref.invalidate(pingProvider),
                  ),
                  data: (result) => Column(
                    key: const Key('ping-success'),
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(Icons.check_circle_outline, color: Colors.green, size: 32),
                      const SizedBox(height: 8),
                      Text('API status: ${result.status}'),
                      Text(
                        'Version ${result.version} · ${result.timestampUtc.toIso8601String()}',
                        style: textTheme.bodySmall,
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
