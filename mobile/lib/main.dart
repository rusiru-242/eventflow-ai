import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'app.dart';
import 'core/env/env.dart';

void main() {
  runApp(
    Env.configError() != null
        ? const ConfigErrorApp()
        // No silent retries: every screen offers its own "Retry".
        : ProviderScope(retry: (_, _) => null, child: const EventFlowApp()),
  );
}
