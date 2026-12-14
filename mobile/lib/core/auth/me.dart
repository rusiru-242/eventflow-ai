/// The signed-in user (GET /api/v1/me).
class Me {
  const Me({
    required this.id,
    required this.email,
    required this.firstName,
    required this.lastName,
    required this.timeZone,
    required this.roles,
    required this.permissions,
  });

  factory Me.fromJson(Map<String, dynamic> j) => Me(
    id: j['id'] as String,
    email: j['email'] as String,
    firstName: j['firstName'] as String,
    lastName: j['lastName'] as String,
    timeZone: j['timeZone'] as String,
    roles: (j['roles'] as List).cast<String>(),
    permissions: (j['permissions'] as List).cast<String>().toSet(),
  );

  final String id;
  final String email;
  final String firstName;
  final String lastName;
  final String timeZone;
  final List<String> roles;
  final Set<String> permissions;

  /// Hiding a screen is a convenience; the API checks every request.
  bool can(String permission) => permissions.contains(permission);

  Map<String, dynamic> toJson() => {
    'id': id,
    'email': email,
    'firstName': firstName,
    'lastName': lastName,
    'timeZone': timeZone,
    'roles': roles,
    'permissions': permissions.toList(),
  };

  @override
  String toString() => 'Me($id)';
}

abstract final class Permissions {
  static const registrationsCreate = 'registrations.create';
  static const registrationsManageOwn = 'registrations.manage_own';
  static const eventsReadOwn = 'events.read_own';
  static const attendeesReadOwn = 'attendees.read_own_events';
  static const attendeesReadAny = 'attendees.read_any';
  static const checkinOwn = 'checkin.perform_own_events';
  static const checkinAny = 'checkin.perform_any';
  static const approvalsDecide = 'approvals.decide_assigned';
  static const approvalsOverride = 'approvals.override';
}
