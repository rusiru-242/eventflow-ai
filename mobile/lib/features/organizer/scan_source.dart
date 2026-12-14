import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import 'package:permission_handler/permission_handler.dart';

import '../../shared/widgets/states.dart';

/// Where scanned codes come from: the camera, or a fake in tests.
typedef ScanSource = Widget Function(BuildContext context, ValueChanged<String> onCode);

final scanSourceProvider = Provider<ScanSource>(
  (ref) =>
      (context, onCode) => CameraScanSource(onCode: onCode),
);

/// The camera preview. The scanner asks for the camera permission itself; a refusal is explained here.
class CameraScanSource extends StatefulWidget {
  const CameraScanSource({super.key, required this.onCode});

  final ValueChanged<String> onCode;

  @override
  State<CameraScanSource> createState() => _CameraScanSourceState();
}

class _CameraScanSourceState extends State<CameraScanSource> {
  final _controller = MobileScannerController(formats: const [BarcodeFormat.qrCode]);

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MobileScanner(
    controller: _controller,
    onDetect: (capture) {
      final value = capture.barcodes.map((b) => b.rawValue).whereType<String>().firstOrNull;
      if (value != null) widget.onCode(value);
    },
    errorBuilder: (context, error) => error.errorCode == MobileScannerErrorCode.permissionDenied
        ? const CameraPermissionDenied()
        : const MessageView(icon: Icons.no_photography_outlined, title: 'The camera is not available'),
  );
}

class CameraPermissionDenied extends StatelessWidget {
  const CameraPermissionDenied({super.key});

  @override
  Widget build(BuildContext context) => const MessageView(
    icon: Icons.no_photography_outlined,
    title: 'Camera access is off',
    message: 'Allow the camera to scan tickets, then come back to this screen.',
    action: FilledButton(onPressed: openAppSettings, child: Text('Open settings')),
  );
}
