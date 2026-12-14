import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

/// The part of a WebSocket the hub client needs.
abstract interface class HubSocket {
  Stream<String> get messages;
  void send(String data);
  Future<void> close();
}

typedef HubConnector = Future<HubSocket> Function(Uri url, Map<String, String> headers);

class _IoHubSocket implements HubSocket {
  _IoHubSocket(this._socket);

  final WebSocket _socket;

  @override
  Stream<String> get messages => _socket.where((m) => m is String).cast<String>();

  @override
  void send(String data) => _socket.add(data);

  @override
  Future<void> close() => _socket.close();
}

final hubConnectorProvider = Provider<HubConnector>(
  (ref) =>
      (url, headers) async =>
          _IoHubSocket(await WebSocket.connect(url.toString(), headers: headers).timeout(const Duration(seconds: 10))),
);

/// A minimal SignalR client (JSON protocol, WebSocket) for the server-to-client notification hub.
///
/// The access token travels in the Authorization header, never in the URL. Every (re)connect negotiates through the
/// authenticated HTTP client, so an expired token is refreshed first. Nothing is logged.
class HubClient {
  HubClient({
    required this.dio,
    required this.connector,
    required this.accessToken,
    required this.onEvent,
    required this.onConnected,
    this.path = '/hubs/notifications',
  });

  final Dio dio;
  final HubConnector connector;
  final String? Function() accessToken;
  final void Function(String target, List<dynamic> arguments) onEvent;

  /// Called after each handshake: events sent while disconnected are lost, so the caller reloads.
  final void Function() onConnected;
  final String path;

  static const _separator = '\x1e';
  static const backoffSeconds = [1, 2, 4, 8, 16, 30];

  HubSocket? _socket;
  StreamSubscription<String>? _subscription;
  Timer? _retry;
  Timer? _ping;
  Timer? _silence;
  int _attempt = 0;
  bool _connecting = false;
  bool _stopped = false;

  bool get connected => _socket != null;

  Future<void> start() async {
    if (_stopped || _connecting || connected) return;
    _retry?.cancel();
    _connecting = true;
    try {
      final negotiation = await dio.post<Map<String, dynamic>>('$path/negotiate?negotiateVersion=1');
      final id = negotiation.data!['connectionToken'] as String;
      final base = Uri.parse(dio.options.baseUrl);
      final url = base.replace(scheme: base.scheme == 'https' ? 'wss' : 'ws', path: path, queryParameters: {'id': id});
      final socket = await connector(url, {'Authorization': 'Bearer ${accessToken() ?? ''}'});
      if (_stopped) {
        await socket.close();
        return;
      }
      _socket = socket;
      _subscription = socket.messages.listen(_receive, onDone: _lost, onError: (_) => _lost(), cancelOnError: true);
      socket.send('${jsonEncode({'protocol': 'json', 'version': 1})}$_separator');
      _heard();
    } on Object {
      _lost();
    } finally {
      _connecting = false;
    }
  }

  /// Skips the backoff wait, for example when the app comes back to the foreground.
  void reconnectNow() {
    _attempt = 0;
    unawaited(start());
  }

  Future<void> stop() async {
    _stopped = true;
    await _drop();
    _retry?.cancel();
  }

  void _receive(String frame) {
    _heard();
    for (final part in frame.split(_separator)) {
      if (part.isEmpty) continue;
      final Map<String, dynamic> message;
      try {
        message = jsonDecode(part) as Map<String, dynamic>;
      } on FormatException {
        continue;
      }
      switch (message['type']) {
        case null:
          // The handshake answer: empty on success.
          if (message['error'] != null) return _lost();
          _attempt = 0;
          _ping = Timer.periodic(const Duration(seconds: 15), (_) => _socket?.send('{"type":6}$_separator'));
          onConnected();
        case 1:
          onEvent(message['target'] as String, message['arguments'] as List<dynamic>);
        case 7:
          return _lost();
      }
    }
  }

  /// The server pings every 15 seconds; a quiet minute means the connection is dead.
  void _heard() {
    _silence?.cancel();
    _silence = Timer(const Duration(seconds: 60), _lost);
  }

  void _lost() {
    unawaited(_drop());
    if (_stopped) return;
    _retry?.cancel();
    final wait = backoffSeconds[_attempt < backoffSeconds.length ? _attempt : backoffSeconds.length - 1];
    _attempt++;
    _retry = Timer(Duration(seconds: wait), () => unawaited(start()));
  }

  Future<void> _drop() async {
    _ping?.cancel();
    _silence?.cancel();
    final socket = _socket;
    final subscription = _subscription;
    _socket = null;
    _subscription = null;
    // Not awaited: the socket must be closed even if cancelling is slow to report back.
    unawaited(subscription?.cancel());
    try {
      await socket?.close();
    } on Object {
      // Already broken.
    }
  }
}
