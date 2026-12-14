import 'package:eventflow_mobile/core/auth/me.dart';
import 'package:eventflow_mobile/core/auth/session.dart';
import 'package:eventflow_mobile/core/env/env.dart';
import 'package:eventflow_mobile/core/router/app_router.dart';
import 'package:eventflow_mobile/core/router/destinations.dart';
import 'package:flutter_test/flutter_test.dart';

import '../../support/fake_api.dart';

Me _me(String role) => Me.fromJson(FakeApi().me(role));

void main() {
  List<String> tabs(String role) => destinationsFor(_me(role)).map((d) => d.label).toList();

  test('the bottom bar follows the permissions', () {
    expect(tabs('attendee'), ['Discover', 'Tickets', 'Alerts']);
    expect(tabs('organizer'), ['Discover', 'Tickets', 'My events', 'Alerts']);
    expect(tabs('approver'), ['Discover', 'Tickets', 'Approvals', 'Alerts']);
    expect(tabs('admin'), ['Discover', 'Tickets', 'My events', 'Approvals', 'Alerts']);
  });

  test('each user starts on the screen of their job', () {
    expect(homePathFor(_me('attendee')), '/discover');
    expect(homePathFor(_me('organizer')), '/events');
    expect(homePathFor(_me('approver')), '/approvals');
  });

  test('signed-out users only see the auth screens', () {
    expect(redirectFor(const SignedOut(), '/tickets'), '/sign-in');
    expect(redirectFor(const SignedOut(), '/register'), isNull);
    expect(redirectFor(const SessionLoading(), '/approvals'), '/');
  });

  test('a screen without the permission sends the user home', () {
    final attendee = SignedIn(_me('attendee'));
    expect(redirectFor(attendee, '/approvals/x'), '/discover');
    expect(redirectFor(attendee, '/events/x/scan'), '/discover');
    expect(redirectFor(attendee, '/tickets/x'), isNull);
    expect(redirectFor(attendee, '/sign-in'), '/discover');
    expect(redirectFor(SignedIn(_me('organizer')), '/events/x/scan'), isNull);
  });

  test('release builds need HTTPS; development builds may use HTTP to a local host', () {
    expect(Env.configError(url: 'https://api.example.com', release: true), isNull);
    expect(Env.configError(url: 'http://10.0.2.2:5000', release: false), isNull);
    expect(Env.configError(url: 'http://localhost:5000', release: false), isNull);
    expect(Env.configError(url: 'http://10.0.2.2:5000', release: true), isNotNull);
    expect(Env.configError(url: 'http://api.example.com', release: false), isNotNull);
    expect(Env.configError(url: '', release: false), isNotNull);
  });
}
