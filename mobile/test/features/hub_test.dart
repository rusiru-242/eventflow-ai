import 'package:flutter_test/flutter_test.dart';

import '../support/fakes.dart';
import '../support/pump.dart';

void main() {
  testWidgets('notifications arrive live; the hub reconnects with a fresh token', (tester) async {
    usePhone(tester);
    final h = await startAs(tester, 'attendee');
    final socket = h.hub.sockets.single;

    // The token is a header, never part of the URL.
    expect(h.hub.urls.single.toString(), 'ws://10.0.2.2:5000/hubs/notifications?id=ct1');
    expect(h.hub.headers.single['Authorization'], startsWith('Bearer access-'));
    expect(socket.sent.first, contains('"protocol":"json"'));

    h.api.addNotification('Your ticket is ready');
    socket.event('unreadCountChanged', {'unread': 3});
    await settle(tester);
    expect(find.text('3'), findsOneWidget);

    await tester.pump(const Duration(seconds: 15));
    expect(socket.sent.last, startsWith('{"type":6}'));

    h.api.expireAccessTokens();
    socket.drop();
    await tester.pump(const Duration(seconds: 1));
    await settle(tester);

    expect(h.hub.sockets, hasLength(2));
    expect(h.hub.headers.last['Authorization'], isNot(h.hub.headers.first['Authorization']));
    await closeApp(tester);
    expect(h.hub.sockets.last.closed, isTrue);
  });

  testWidgets('a refused connection is retried with growing pauses', (tester) async {
    usePhone(tester);
    final h = Harness()..hub.refuse = true;
    await startAs(tester, 'attendee', harness: h);
    final first = h.hub.urls.length;

    for (var second = 0; second < 30; second++) {
      await tester.pump(const Duration(seconds: 1));
    }

    expect(h.hub.urls.length, greaterThan(first));
    expect(h.hub.urls.length, lessThan(8));
    await closeApp(tester);
  });
}
