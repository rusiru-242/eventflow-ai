import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:qr_flutter/qr_flutter.dart';

import '../test/support/fake_api.dart';
import '../test/support/fakes.dart';
import 'device.dart';

/// The two main flows on a device, against the in-memory API: `flutter test integration_test/flows_test.dart`.
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  Future<Harness> start(WidgetTester tester, String role) async {
    final h = Harness();
    await tester.pumpWidget(h.app());
    await signIn(tester, '$role@eventflow.test', 'Passw0rd!x');
    return h;
  }

  testWidgets('sign in, browse, register and open the ticket', (tester) async {
    final h = await start(tester, 'attendee');
    await tapText(tester, 'Colombo Tech Summit');
    await tapText(tester, 'Register');
    await waitFor(tester, find.text('Show ticket'));
    await tapText(tester, 'Show ticket');

    await waitFor(tester, find.byType(QrImageView));
    expect(h.api.registered, isTrue);
  });

  testWidgets('an organizer checks a ticket in with a fake scanner', (tester) async {
    final h = await start(tester, 'organizer');
    await tapText(tester, 'Colombo Tech Summit');
    await tapText(tester, 'Check in tickets');
    await waitFor(tester, find.text('Fake camera'));

    h.scanner.scan('EF1.$ticketId.x');
    await waitFor(tester, find.text('Checked in'));
    await tapText(tester, 'Scan next');
    h.scanner.scan('EF1.$ticketId.x');
    await waitFor(tester, find.text('Already checked in'));
    expect(h.api.checkedIn, isTrue);
  });
}
