/** `<input type="date">` value → the UTC instant at the start or end of that day. */
export function dayBound(date: string, end: boolean): string | undefined {
  return date ? `${date}T${end ? '23:59:59' : '00:00:00'}Z` : undefined
}

/** "EventOrganizer" → "Event organizer". */
export function roleLabel(role: string): string {
  const words = role.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}
