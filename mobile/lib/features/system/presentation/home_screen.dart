import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/theme/app_tokens.dart';
import '../../../shared/widgets/error_view.dart';
import '../data/ping_repository.dart';

class HomeScreen extends ConsumerWidget {
  const HomeScreen({super.key});

  static const String path = '/';

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final ping = ref.watch(pingProvider);
    final textTheme = Theme.of(context).textTheme;
    final palette = AppPalette.of(context);

    return Scaffold(
      body: SafeArea(
        child: Center(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text('EventFlow AI', style: textTheme.headlineMedium),
                const SizedBox(height: AppTokens.spacing * 2),
                Text(
                  'AI-powered event management',
                  style: textTheme.bodyMedium?.copyWith(color: palette.mutedForeground),
                ),
                const SizedBox(height: AppTokens.spacing * 6),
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
                  data: (result) => Card(
                    key: const Key('ping-success'),
                    child: Padding(
                      padding: const EdgeInsets.all(AppTokens.spacing * 5),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          // Status shown as icon + text on a tone background: never colour alone.
                          DecoratedBox(
                            decoration: BoxDecoration(
                              color: palette.statusSuccess,
                              borderRadius: BorderRadius.circular(999),
                            ),
                            child: Padding(
                              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 4),
                              child: Row(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  Icon(
                                    Icons.check_circle_outline,
                                    key: const Key('ping-success-icon'),
                                    color: palette.statusSuccessForeground,
                                    size: 18,
                                  ),
                                  const SizedBox(width: 6),
                                  Text(
                                    'API status: ${result.status}',
                                    style: textTheme.labelLarge?.copyWith(color: palette.statusSuccessForeground),
                                  ),
                                ],
                              ),
                            ),
                          ),
                          const SizedBox(height: AppTokens.spacing * 3),
                          Text(
                            'Version ${result.version} · ${result.timestampUtc.toIso8601String()}',
                            style: textTheme.bodySmall,
                          ),
                        ],
                      ),
                    ),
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
