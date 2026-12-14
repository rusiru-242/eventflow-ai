import 'package:flutter/material.dart';

import '../../core/network/api_exception.dart';
import '../../core/theme/app_tokens.dart';

/// The frame of the signed-out screens: a scrolling form that shows the API's answer and blocks double submits.
class AuthForm extends StatefulWidget {
  const AuthForm({
    super.key,
    required this.title,
    required this.fields,
    required this.action,
    required this.onSubmit,
    this.intro,
    this.notice,
    this.links = const [],
  });

  final String title;
  final String? intro;
  final String? notice;
  final List<Widget> fields;
  final String action;

  /// Returns a success message to show, or null.
  final Future<String?> Function() onSubmit;
  final List<Widget> links;

  @override
  State<AuthForm> createState() => _AuthFormState();
}

class _AuthFormState extends State<AuthForm> {
  final _form = GlobalKey<FormState>();
  bool _busy = false;
  String? _error;
  String? _done;

  Future<void> _submit() async {
    if (_busy || !_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
      _done = null;
    });
    try {
      final message = await widget.onSubmit();
      if (mounted) setState(() => _done = message);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final palette = AppPalette.of(context);

    Widget banner(String text, Color background, Color foreground, IconData icon) => Semantics(
      liveRegion: true,
      child: Card(
        color: background,
        child: ListTile(
          leading: Icon(icon, color: foreground),
          title: Text(text, style: theme.textTheme.bodyMedium?.copyWith(color: foreground)),
        ),
      ),
    );

    return Scaffold(
      appBar: AppBar(),
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Form(
                key: _form,
                child: AutofillGroup(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Semantics(header: true, child: Text(widget.title, style: theme.textTheme.headlineSmall)),
                      if (widget.intro != null) ...[const SizedBox(height: 8), Text(widget.intro!)],
                      const SizedBox(height: 16),
                      if (widget.notice != null)
                        banner(
                          widget.notice!,
                          palette.statusWarning,
                          palette.statusWarningForeground,
                          Icons.info_outline,
                        ),
                      if (_error != null)
                        banner(_error!, palette.statusDanger, palette.statusDangerForeground, Icons.error_outline),
                      if (_done != null)
                        banner(
                          _done!,
                          palette.statusSuccess,
                          palette.statusSuccessForeground,
                          Icons.check_circle_outline,
                        ),
                      for (final field in widget.fields) Padding(padding: const EdgeInsets.only(top: 12), child: field),
                      const SizedBox(height: 20),
                      FilledButton(
                        onPressed: _busy ? null : _submit,
                        child: _busy
                            ? const SizedBox.square(
                                dimension: 20,
                                child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Please wait'),
                              )
                            : Text(widget.action),
                      ),
                      const SizedBox(height: 8),
                      ...widget.links,
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

String? requiredField(String? value) => (value ?? '').trim().isEmpty ? 'Required.' : null;

String? emailValidator(String? value) =>
    RegExp(r'^[^@\s]+@[^@\s]+\.[^@\s]+$').hasMatch((value ?? '').trim()) ? null : 'Enter an e-mail address.';

/// A password field with a show/hide button.
class PasswordField extends StatefulWidget {
  const PasswordField({
    super.key,
    required this.controller,
    this.label = 'Password',
    this.validator,
    this.isNew = false,
  });

  final TextEditingController controller;
  final String label;
  final FormFieldValidator<String>? validator;
  final bool isNew;

  @override
  State<PasswordField> createState() => _PasswordFieldState();
}

class _PasswordFieldState extends State<PasswordField> {
  bool _visible = false;

  @override
  Widget build(BuildContext context) => TextFormField(
    controller: widget.controller,
    obscureText: !_visible,
    enableSuggestions: false,
    autocorrect: false,
    autofillHints: [widget.isNew ? AutofillHints.newPassword : AutofillHints.password],
    decoration: InputDecoration(
      labelText: widget.label,
      errorMaxLines: 3,
      suffixIcon: IconButton(
        tooltip: _visible ? 'Hide password' : 'Show password',
        icon: Icon(_visible ? Icons.visibility_off_outlined : Icons.visibility_outlined),
        onPressed: () => setState(() => _visible = !_visible),
      ),
    ),
    validator: widget.validator ?? requiredField,
  );
}
