import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/auth/me.dart';
import '../../core/auth/session.dart';
import '../../core/network/api_exception.dart';
import '../../shared/widgets/states.dart';
import '../auth/auth_form.dart';
import '../auth/auth_repository.dart';
import '../push/push.dart';
import 'account_repository.dart';

class AccountScreen extends ConsumerWidget {
  const AccountScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final me = ref.watch(meProvider);
    if (me == null) return const Scaffold();
    return Scaffold(
      appBar: AppBar(title: const Text('Account')),
      body: PageList(
        children: [
          Text(me.email, style: Theme.of(context).textTheme.bodyLarge),
          const SectionTitle('Profile'),
          _ProfileForm(me: me),
          const SectionTitle('Settings'),
          ListTile(
            leading: const Icon(Icons.tune),
            title: const Text('Notification preferences'),
            onTap: () => context.push('/account/preferences'),
          ),
          ListTile(
            leading: const Icon(Icons.devices_outlined),
            title: const Text('Sessions and devices'),
            onTap: () => context.push('/account/sessions'),
          ),
          ListTile(
            leading: const Icon(Icons.notifications_active_outlined),
            title: const Text('Push notifications'),
            onTap: () async {
              final message = await ref.read(pushServiceProvider).enable();
              if (context.mounted) showMessage(context, message);
            },
          ),
          ListTile(
            leading: const Icon(Icons.password_outlined),
            title: const Text('Change password'),
            onTap: () => showDialog<void>(context: context, builder: (_) => const _PasswordDialog()),
          ),
          const SizedBox(height: 16),
          OutlinedButton.icon(
            onPressed: () => ref.read(sessionProvider.notifier).signOut(),
            icon: const Icon(Icons.logout),
            label: const Text('Sign out'),
          ),
        ],
      ),
    );
  }
}

class _ProfileForm extends ConsumerStatefulWidget {
  const _ProfileForm({required this.me});

  final Me me;

  @override
  ConsumerState<_ProfileForm> createState() => _ProfileFormState();
}

class _ProfileFormState extends ConsumerState<_ProfileForm> {
  final _form = GlobalKey<FormState>();
  late final _first = TextEditingController(text: widget.me.firstName);
  late final _last = TextEditingController(text: widget.me.lastName);
  late final _zone = TextEditingController(text: widget.me.timeZone);
  bool _busy = false;

  @override
  void dispose() {
    _first.dispose();
    _last.dispose();
    _zone.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() => _busy = true);
    var message = 'Profile saved.';
    try {
      await ref.read(accountRepositoryProvider).updateProfile(_first.text, _last.text, _zone.text);
      await ref.read(sessionProvider.notifier).reloadMe();
    } on ApiException catch (e) {
      message = e.message;
    }
    if (!mounted) return;
    setState(() => _busy = false);
    showMessage(context, message);
  }

  @override
  Widget build(BuildContext context) => Form(
    key: _form,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextFormField(
          controller: _first,
          decoration: const InputDecoration(labelText: 'First name'),
          validator: requiredField,
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _last,
          decoration: const InputDecoration(labelText: 'Last name'),
          validator: requiredField,
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _zone,
          decoration: const InputDecoration(labelText: 'Time zone (for example Asia/Colombo)'),
          validator: requiredField,
        ),
        const SizedBox(height: 12),
        FilledButton(onPressed: _busy ? null : _save, child: const Text('Save profile')),
      ],
    ),
  );
}

class _PasswordDialog extends ConsumerStatefulWidget {
  const _PasswordDialog();

  @override
  ConsumerState<_PasswordDialog> createState() => _PasswordDialogState();
}

class _PasswordDialogState extends ConsumerState<_PasswordDialog> {
  final _form = GlobalKey<FormState>();
  final _current = TextEditingController();
  final _next = TextEditingController();
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _current.dispose();
    _next.dispose();
    super.dispose();
  }

  Future<void> _change() async {
    if (!_form.currentState!.validate()) return;
    setState(() => _busy = true);
    final session = ref.read(sessionProvider.notifier);
    final navigator = Navigator.of(context);
    try {
      await ref.read(accountRepositoryProvider).changePassword(_current.text, _next.text);
      navigator.pop();
      await session.endLocally('Password changed. Sign in with the new one.');
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _error = e.message;
          _busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: const Text('Change password'),
    content: Form(
      key: _form,
      child: Column(
        children: [
          const Text('You will be signed out everywhere.'),
          if (_error != null) Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
          const SizedBox(height: 12),
          PasswordField(controller: _current, label: 'Current password'),
          const SizedBox(height: 12),
          PasswordField(
            controller: _next,
            label: 'New password',
            isNew: true,
            validator: (v) => passwordProblem(v ?? ''),
          ),
        ],
      ),
    ),
    actions: [
      TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
      FilledButton(onPressed: _busy ? null : _change, child: const Text('Change')),
    ],
  );
}
