import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/auth/session.dart';
import '../../core/network/api_exception.dart';
import 'auth_form.dart';
import 'auth_repository.dart';

TextFormField _emailField(TextEditingController controller) => TextFormField(
  controller: controller,
  keyboardType: TextInputType.emailAddress,
  autocorrect: false,
  autofillHints: const [AutofillHints.email],
  decoration: const InputDecoration(labelText: 'E-mail'),
  validator: emailValidator,
);

class SignInScreen extends ConsumerStatefulWidget {
  const SignInScreen({super.key});

  @override
  ConsumerState<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends ConsumerState<SignInScreen> {
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _unconfirmed = false;

  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final session = ref.watch(sessionProvider);
    return AuthForm(
      title: 'Sign in to EventFlow',
      notice: session is SignedOut ? session.message : null,
      fields: [
        _emailField(_email),
        PasswordField(controller: _password),
      ],
      action: 'Sign in',
      onSubmit: () async {
        try {
          await ref.read(sessionProvider.notifier).signIn(_email.text, _password.text);
        } on ApiException catch (e) {
          if (e.type == 'email-not-confirmed' && mounted) setState(() => _unconfirmed = true);
          rethrow;
        }
        return null;
      },
      links: [
        if (_unconfirmed)
          TextButton(
            onPressed: () => context.push('/confirm-email?email=${Uri.encodeQueryComponent(_email.text.trim())}'),
            child: const Text('Confirm your e-mail'),
          ),
        TextButton(onPressed: () => context.push('/forgot-password'), child: const Text('Forgot your password?')),
        TextButton(onPressed: () => context.push('/register'), child: const Text('Create an attendee account')),
      ],
    );
  }
}

class RegisterScreen extends ConsumerStatefulWidget {
  const RegisterScreen({super.key});

  @override
  ConsumerState<RegisterScreen> createState() => _RegisterScreenState();
}

class _RegisterScreenState extends ConsumerState<RegisterScreen> {
  final _first = TextEditingController();
  final _last = TextEditingController();
  final _email = TextEditingController();
  final _password = TextEditingController();

  @override
  void dispose() {
    for (final c in [_first, _last, _email, _password]) {
      c.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AuthForm(
    title: 'Create your account',
    intro: 'For attendees. Staff accounts are created by an administrator.',
    fields: [
      TextFormField(
        controller: _first,
        autofillHints: const [AutofillHints.givenName],
        decoration: const InputDecoration(labelText: 'First name'),
        validator: requiredField,
      ),
      TextFormField(
        controller: _last,
        autofillHints: const [AutofillHints.familyName],
        decoration: const InputDecoration(labelText: 'Last name'),
        validator: requiredField,
      ),
      _emailField(_email),
      PasswordField(controller: _password, isNew: true, validator: (v) => passwordProblem(v ?? '')),
    ],
    action: 'Create account',
    onSubmit: () async {
      await ref
          .read(authRepositoryProvider)
          .register(
            email: _email.text,
            password: _password.text,
            firstName: _first.text,
            lastName: _last.text,
            timeZone: 'Asia/Colombo',
          );
      if (context.mounted) context.go('/confirm-email?email=${Uri.encodeQueryComponent(_email.text.trim())}');
      return null;
    },
    links: [TextButton(onPressed: () => context.go('/sign-in'), child: const Text('I already have an account'))],
  );
}

class ConfirmEmailScreen extends ConsumerStatefulWidget {
  const ConfirmEmailScreen({super.key, this.email});

  final String? email;

  @override
  ConsumerState<ConfirmEmailScreen> createState() => _ConfirmEmailScreenState();
}

class _ConfirmEmailScreenState extends ConsumerState<ConfirmEmailScreen> {
  final _link = TextEditingController();

  @override
  void dispose() {
    _link.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AuthForm(
    title: 'Confirm your e-mail',
    intro:
        'We sent a confirmation link to ${widget.email ?? 'your e-mail address'}. '
        'Open it, or paste it here, then sign in.',
    fields: [
      TextFormField(
        controller: _link,
        autocorrect: false,
        decoration: const InputDecoration(labelText: 'Confirmation link'),
        validator: (v) => EmailLink.parse(v ?? '') == null ? 'Paste the whole link from the e-mail.' : null,
      ),
    ],
    action: 'Confirm',
    onSubmit: () async {
      await ref.read(authRepositoryProvider).confirmEmail(EmailLink.parse(_link.text)!);
      return 'E-mail confirmed. You can sign in.';
    },
    links: [TextButton(onPressed: () => context.go('/sign-in'), child: const Text('Back to sign in'))],
  );
}

class ForgotPasswordScreen extends ConsumerStatefulWidget {
  const ForgotPasswordScreen({super.key});

  @override
  ConsumerState<ForgotPasswordScreen> createState() => _ForgotPasswordScreenState();
}

class _ForgotPasswordScreenState extends ConsumerState<ForgotPasswordScreen> {
  final _email = TextEditingController();

  @override
  void dispose() {
    _email.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AuthForm(
    title: 'Reset your password',
    intro: 'We will e-mail you a reset link.',
    fields: [_emailField(_email)],
    action: 'Send link',
    onSubmit: () async {
      await ref.read(authRepositoryProvider).forgotPassword(_email.text);
      return 'If that address has an account, a reset link is on its way.';
    },
    links: [
      TextButton(onPressed: () => context.push('/reset-password'), child: const Text('I have a reset link')),
      TextButton(onPressed: () => context.go('/sign-in'), child: const Text('Back to sign in')),
    ],
  );
}

class ResetPasswordScreen extends ConsumerStatefulWidget {
  const ResetPasswordScreen({super.key});

  @override
  ConsumerState<ResetPasswordScreen> createState() => _ResetPasswordScreenState();
}

class _ResetPasswordScreenState extends ConsumerState<ResetPasswordScreen> {
  final _link = TextEditingController();
  final _password = TextEditingController();

  @override
  void dispose() {
    _link.dispose();
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AuthForm(
    title: 'Choose a new password',
    fields: [
      TextFormField(
        controller: _link,
        autocorrect: false,
        decoration: const InputDecoration(labelText: 'Reset link'),
        validator: (v) => EmailLink.parse(v ?? '') == null ? 'Paste the whole link from the e-mail.' : null,
      ),
      PasswordField(
        controller: _password,
        label: 'New password',
        isNew: true,
        validator: (v) => passwordProblem(v ?? ''),
      ),
    ],
    action: 'Set password',
    onSubmit: () async {
      await ref.read(authRepositoryProvider).resetPassword(EmailLink.parse(_link.text)!, _password.text);
      return 'Password changed. Sign in with it.';
    },
    links: [TextButton(onPressed: () => context.go('/sign-in'), child: const Text('Back to sign in'))],
  );
}
