import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../features/account/account_screen.dart';
import '../../features/account/preferences_screen.dart';
import '../../features/account/sessions_screen.dart';
import '../../features/approver/approval_screen.dart';
import '../../features/approver/approvals_screen.dart';
import '../../features/attendee/discover_screen.dart';
import '../../features/attendee/event_screen.dart';
import '../../features/attendee/ticket_screen.dart';
import '../../features/attendee/tickets_screen.dart';
import '../../features/auth/auth_screens.dart';
import '../../features/notifications/alerts_screen.dart';
import '../../features/organizer/event_overview_screen.dart';
import '../../features/organizer/my_events_screen.dart';
import '../../features/organizer/registrations_screen.dart';
import '../../features/organizer/scanner_screen.dart';
import '../../shared/widgets/states.dart';
import '../auth/me.dart';
import '../auth/session.dart';
import 'app_shell.dart';
import 'destinations.dart';

const _signedOutPaths = {'/sign-in', '/register', '/forgot-password', '/reset-password', '/confirm-email'};

/// Where a navigation must go instead, or null. Signed-out users only see the auth screens; a screen whose permission
/// the user lacks sends them home (the API would refuse it anyway).
String? redirectFor(SessionState session, String path) {
  switch (session) {
    case SessionLoading():
      return path == '/' ? null : '/';
    case SignedOut():
      return _signedOutPaths.contains(path) ? null : '/sign-in';
    case SignedIn(:final me):
      if (path == '/' || _signedOutPaths.contains(path)) return homePathFor(me);
      final section = '/${path.split('/')[1]}';
      final guarded = [ticketsDestination, eventsDestination, approvalsDestination].map((d) => d.path);
      if (guarded.contains(section) && !destinationsFor(me).any((d) => d.path == section)) return homePathFor(me);
      if (path.endsWith('/scan') && !me.can(Permissions.checkinOwn) && !me.can(Permissions.checkinAny)) {
        return homePathFor(me);
      }
      return null;
  }
}

final appRouterProvider = Provider<GoRouter>((ref) {
  final changes = ValueNotifier(0);
  ref.listen(sessionProvider, (_, _) => changes.value++);

  GoRoute tab(String path, Widget screen) => GoRoute(
    path: path,
    pageBuilder: (context, state) => NoTransitionPage(child: screen),
  );
  String id(GoRouterState state) => state.pathParameters['id']!;

  final router = GoRouter(
    initialLocation: '/',
    refreshListenable: changes,
    redirect: (context, state) => redirectFor(ref.read(sessionProvider), state.uri.path),
    routes: [
      GoRoute(
        path: '/',
        builder: (_, _) => const Scaffold(body: LoadingView(label: 'Starting…')),
      ),
      GoRoute(path: '/sign-in', builder: (_, _) => const SignInScreen()),
      GoRoute(path: '/register', builder: (_, _) => const RegisterScreen()),
      GoRoute(path: '/forgot-password', builder: (_, _) => const ForgotPasswordScreen()),
      GoRoute(path: '/reset-password', builder: (_, _) => const ResetPasswordScreen()),
      GoRoute(
        path: '/confirm-email',
        builder: (_, state) => ConfirmEmailScreen(email: state.uri.queryParameters['email']),
      ),
      ShellRoute(
        builder: (context, state, child) => AppShell(path: state.uri.path, child: child),
        routes: [
          tab('/discover', const DiscoverScreen()),
          tab('/tickets', const TicketsScreen()),
          tab('/events', const MyEventsScreen()),
          tab('/approvals', const ApprovalsScreen()),
          tab('/alerts', const AlertsScreen()),
        ],
      ),
      GoRoute(
        path: '/discover/:slug',
        builder: (_, state) => EventScreen(slug: state.pathParameters['slug']!),
      ),
      GoRoute(
        path: '/tickets/:id',
        builder: (_, state) => TicketScreen(ticketId: id(state)),
      ),
      GoRoute(
        path: '/events/:id',
        builder: (_, state) => EventOverviewScreen(eventId: id(state)),
      ),
      GoRoute(
        path: '/events/:id/registrations',
        builder: (_, state) => RegistrationsScreen(eventId: id(state)),
      ),
      GoRoute(
        path: '/events/:id/scan',
        builder: (_, state) => ScannerScreen(eventId: id(state)),
      ),
      GoRoute(
        path: '/approvals/:id',
        builder: (_, state) => ApprovalScreen(approvalId: id(state)),
      ),
      GoRoute(path: '/account', builder: (_, _) => const AccountScreen()),
      GoRoute(path: '/account/preferences', builder: (_, _) => const PreferencesScreen()),
      GoRoute(path: '/account/sessions', builder: (_, _) => const SessionsScreen()),
    ],
  );
  ref.onDispose(() {
    router.dispose();
    changes.dispose();
  });
  return router;
});
