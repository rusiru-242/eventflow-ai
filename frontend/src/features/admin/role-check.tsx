import { useId } from 'react'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { roleLabel } from '@/features/admin/labels'

export function RoleCheck({
  role,
  checked,
  onChange,
}: {
  role: string
  checked: boolean
  onChange: (checked: boolean) => void
}) {
  const id = useId()
  return (
    <div className="flex items-center gap-2">
      <Checkbox
        id={id}
        checked={checked}
        onCheckedChange={(value) => {
          onChange(value === true)
        }}
      />
      <Label htmlFor={id} className="font-normal">
        {roleLabel(role)}
      </Label>
    </div>
  )
}
