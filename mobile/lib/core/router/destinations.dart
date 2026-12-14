import 'package:flutter/material.dart';

import '../auth/me.dart';

class Destination {
  const Destination(this.path, this.label, this.icon, this.selectedIcon);

  final String path;
  final String label;
  final IconData icon;
  final IconData selectedIcon;
}

const discoverDestination = Destination('/discover', 'Discover', Icons.explore_outlined, Icons.explore);
const ticketsDestination = Destination(
  '/tickets',
  'Tickets',
  Icons.confirmation_number_outlined,
  Icons.confirmation_number,
);
const eventsDestination = Destination('/events', 'My events', Icons.event_outlined, Icons.event);
const approvalsDestination = Destination('/approvals', 'Approvals', Icons.fact_check_outlined, Icons.fact_check);
const alertsDestination = Destination('/alerts', 'Alerts', Icons.notifications_outlined, Icons.notifications);

/// The bottom bar, built from the permissions GET /me returns (never from role names). The account screen is in the
/// app bar, so even a user with every permission has at most five tabs.
List<Destination> destinationsFor(Me me) => [
  discoverDestination,
  if (me.can(Permissions.registrationsManageOwn)) ticketsDestination,
  if (me.can(Permissions.eventsReadOwn)) eventsDestination,
  if (me.can(Permissions.approvalsDecide) || me.can(Permissions.approvalsOverride)) approvalsDestination,
  alertsDestination,
];

/// The screen a user starts on: what their role is there to do.
String homePathFor(Me me) {
  if (me.can(Permissions.approvalsDecide)) return approvalsDestination.path;
  if (me.can(Permissions.eventsReadOwn)) return eventsDestination.path;
  return discoverDestination.path;
}
