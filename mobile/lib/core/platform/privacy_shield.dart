import 'package:flutter/material.dart';

/// Covers the app while it is not in the foreground, so the app switcher shows no tickets, names or approvals. On
/// Android the activity also asks the system not to keep a recents screenshot (MainActivity).
class PrivacyShield extends StatefulWidget {
  const PrivacyShield({super.key, required this.child});

  final Widget child;

  @override
  State<PrivacyShield> createState() => _PrivacyShieldState();
}

class _PrivacyShieldState extends State<PrivacyShield> with WidgetsBindingObserver {
  bool _hidden = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    // `inactive` also means a system dialog is on top (a permission prompt): covering then is harmless.
    final hidden = state != AppLifecycleState.resumed;
    if (hidden != _hidden) setState(() => _hidden = hidden);
  }

  @override
  Widget build(BuildContext context) => Stack(
    children: [
      widget.child,
      if (_hidden)
        Positioned.fill(
          child: ColoredBox(
            key: const Key('privacy-cover'),
            color: Theme.of(context).scaffoldBackgroundColor,
            child: const Center(child: Icon(Icons.lock_outline, size: 40, semanticLabel: 'EventFlow is hidden')),
          ),
        ),
    ],
  );
}
