import 'dart:async';
import 'dart:convert';

import 'package:eventflow_mobile/app.dart';
import 'package:eventflow_mobile/core/auth/secure_store.dart';
import 'package:eventflow_mobile/core/network/api_client.dart';
import 'package:eventflow_mobile/features/attendee/ticket_screen.dart';
import 'package:eventflow_mobile/features/notifications/hub_client.dart';
import 'package:eventflow_mobile/features/organizer/scan_source.dart';
import 'package:eventflow_mobile/features/push/push.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart';

import 'fake_api.dart';

class MemoryStore implements SecureStore {
  final Map<String, String> values = {};

  @override
  Future<String?> read(String key) async => values[key];

  @override
  Future<void> write(String key, String value) async => values[key] = value;

  @override
  Future<void> delete(String key) async => values.remove(key);

  @override
  Future<void> clear() async => values.clear();
}

class FakeHubSocket implements HubSocket {
  final _incoming = StreamController<String>.broadcast();
  final List<String> sent = [];
  bool closed = false;

  @override
  Stream<String> get messages => _incoming.stream;

  @override
  void send(String data) {
    sent.add(data);
    if (data.contains('"protocol"')) scheduleMicrotask(() => receive('{}\x1e'));
  }

  void receive(String frame) {
    if (!closed) _incoming.add(frame);
  }

  /// A server event, as the hub sends it.
  void event(String target, Object argument) => receive(
    '${jsonEncode({
      'type': 1,
      'target': target,
      'arguments': [argument],
    })}\x1e',
  );

  void drop() => _incoming.addError(StateError('connection lost'));

  @override
  Future<void> close() async => closed = true;
}

class FakeHub {
  final List<FakeHubSocket> sockets = [];
  final List<Uri> urls = [];
  final List<Map<String, String>> headers = [];
  bool refuse = false;

  Future<HubSocket> connect(Uri url, Map<String, String> requestHeaders) async {
    urls.add(url);
    headers.add(requestHeaders);
    if (refuse) throw StateError('refused');
    final socket = FakeHubSocket();
    sockets.add(socket);
    return socket;
  }
}

class FakeBrightness implements BrightnessControl {
  int boosts = 0;
  int restores = 0;

  @override
  Future<void> boost() async => boosts++;

  @override
  Future<void> restore() async => restores++;
}

/// Stands in for the camera: tests call [scan].
class FakeScanner {
  ValueChanged<String>? _onCode;

  void scan(String code) => _onCode!(code);

  Widget build(BuildContext context, ValueChanged<String> onCode) {
    _onCode = onCode;
    return const Center(child: Text('Fake camera'));
  }
}

/// The app wired to the fakes.
class Harness {
  Harness({FakeApi? api, MemoryStore? store}) : api = api ?? FakeApi(), store = store ?? MemoryStore();

  final FakeApi api;
  final MemoryStore store;
  final FakeHub hub = FakeHub();
  final FakeBrightness brightness = FakeBrightness();
  final FakeScanner scanner = FakeScanner();

  List<Override> get overrides => [
    apiBaseUrlProvider.overrideWithValue('http://10.0.2.2:5000'),
    httpAdapterProvider.overrideWithValue(api),
    secureStoreProvider.overrideWithValue(store),
    hubConnectorProvider.overrideWithValue(hub.connect),
    brightnessControlProvider.overrideWithValue(brightness),
    scanSourceProvider.overrideWithValue(scanner.build),
    devicePlatformProvider.overrideWithValue('android'),
  ];

  Widget app({ThemeMode themeMode = ThemeMode.system}) => ProviderScope(
    retry: (_, _) => null,
    overrides: overrides,
    child: EventFlowApp(themeMode: themeMode),
  );
}
