import { describe, expect, it } from 'vitest'
import design from '../../../docs/DATABASE_DESIGN.md?raw'
import { ROLE_NAMES, ROLE_PERMISSIONS } from '@/test/roles'

/** Parses the "Role → permission mapping" table of DATABASE_DESIGN §7. */
function designMatrix(): Record<string, string[]> {
  const lines = design.replace(/\r\n/g, '\n').split('\n')
  const header = lines.findIndex((line) => /^\| Permission \| Attendee \|/.test(line))
  if (header < 0) throw new Error('Role matrix not found in DATABASE_DESIGN.md')
  const roles = (lines[header] ?? '')
    .split('|')
    .slice(2, -1)
    .map((cell) => cell.trim())
  const matrix: Record<string, string[]> = Object.fromEntries(roles.map((role) => [role, []]))
  for (const line of lines.slice(header + 2)) {
    if (!line.startsWith('|')) break
    const cells = line
      .split('|')
      .slice(1, -1)
      .map((cell) => cell.trim())
    const permission = cells[0] ?? ''
    roles.forEach((role, index) => {
      if (cells[index + 1] === '✔') matrix[role]?.push(permission)
    })
  }
  return matrix
}

describe('role fixture', () => {
  it('matches the role → permission matrix in DATABASE_DESIGN §7', () => {
    const matrix = designMatrix()
    expect(Object.keys(matrix).sort()).toEqual([...ROLE_NAMES].sort())
    for (const role of ROLE_NAMES) {
      expect([...ROLE_PERMISSIONS[role]].sort(), role).toEqual([...(matrix[role] ?? [])].sort())
    }
    expect(ROLE_PERMISSIONS.SystemAdministrator).toHaveLength(41)
  })
})
