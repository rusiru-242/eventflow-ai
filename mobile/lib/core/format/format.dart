import 'package:intl/intl.dart';
import 'package:timezone/data/latest.dart' as tzdata;
import 'package:timezone/timezone.dart' as tz;

/// Times arrive in UTC and are shown in the event's time zone (with its offset); money is a decimal string.
abstract final class Format {
  static bool _ready = false;

  static tz.TZDateTime inZone(String iso, String? zone) {
    if (!_ready) {
      tzdata.initializeTimeZones();
      _ready = true;
    }
    tz.Location location;
    try {
      location = tz.getLocation(zone ?? 'UTC');
    } on tz.LocationNotFoundException {
      location = tz.UTC;
    }
    return tz.TZDateTime.from(DateTime.parse(iso), location);
  }

  static String _offset(Duration offset) {
    if (offset == Duration.zero) return 'UTC';
    final minutes = offset.inMinutes.abs();
    final rest = minutes % 60 == 0 ? '' : ':${(minutes % 60).toString().padLeft(2, '0')}';
    return 'GMT${offset.isNegative ? '-' : '+'}${minutes ~/ 60}$rest';
  }

  static String dateTime(String iso, String? zone) {
    final t = inZone(iso, zone);
    return '${DateFormat('EEE, d MMM y, HH:mm').format(t)} (${_offset(t.timeZoneOffset)})';
  }

  static String range(String? from, String? to, String? zone) {
    if (from == null) return 'Date not set';
    if (to == null) return dateTime(from, zone);
    final a = inZone(from, zone);
    final b = inZone(to, zone);
    final day = DateFormat('EEE, d MMM y');
    final time = DateFormat('HH:mm');
    final end = day.format(a) == day.format(b) ? time.format(b) : '${day.format(b)}, ${time.format(b)}';
    return '${day.format(a)}, ${time.format(a)} – $end (${_offset(a.timeZoneOffset)})';
  }

  static String money(String amount, String currency) {
    final parts = amount.split('.');
    final negative = parts.first.startsWith('-');
    final digits = negative ? parts.first.substring(1) : parts.first;
    final grouped = digits.replaceAllMapped(RegExp(r'(\d)(?=(\d{3})+$)'), (m) => '${m[1]},');
    final decimals = (parts.length > 1 ? parts[1] : '').padRight(2, '0');
    return '$currency ${negative ? '-' : ''}$grouped.$decimals';
  }

  static String ago(String iso, {DateTime? now}) {
    final difference = (now ?? DateTime.now()).toUtc().difference(DateTime.parse(iso).toUtc());
    if (difference.inMinutes < 1) return 'just now';
    if (difference.inHours < 1) return '${difference.inMinutes} min ago';
    if (difference.inDays < 1) return '${difference.inHours} h ago';
    return '${difference.inDays} d ago';
  }

  /// `ChangesRequested` → `Changes requested`.
  static String words(String name) {
    final spaced = name.replaceAllMapped(RegExp(r'(?<=[a-z])([A-Z])'), (m) => ' ${m[1]!.toLowerCase()}');
    return spaced.isEmpty ? spaced : spaced[0].toUpperCase() + spaced.substring(1);
  }
}
