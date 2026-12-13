import type { ColumnDef } from '@tanstack/react-table'
import { Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { DataTable } from '@/components/data-table'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { PAGE_SIZE, SectionTabs, SelectField } from '@/features/admin/ui'
import { RESOURCE_TABS } from '@/features/admin/section-links'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import {
  useCreateEquipment,
  useCreateEquipmentCategory,
  useDeleteEquipmentCategory,
  useEquipmentCategories,
  useEquipmentList,
  useUpdateEquipmentCategory,
} from '@/features/resources/api'
import type { EquipmentCategory, EquipmentSummary } from '@/lib/api/types'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'

const columns: ColumnDef<EquipmentSummary>[] = [
  {
    id: 'name',
    header: 'Item',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/admin/resources/${row.original.id}`} className="font-medium hover:underline">
          {row.original.name}
        </Link>
        <span className="text-xs text-muted-foreground">
          {row.original.sku} · {row.original.categoryName}
        </span>
      </div>
    ),
  },
  {
    id: 'stock',
    header: 'Stock',
    cell: ({ row }) => `${String(row.original.capacity)} of ${String(row.original.totalQuantity)} usable`,
  },
  { id: 'rate', header: 'Per day', cell: ({ row }) => `${row.original.currency} ${row.original.dailyRate}` },
  {
    id: 'kind',
    header: 'Kind',
    cell: ({ row }) =>
      `${row.original.isSerialized ? 'Serialized' : 'Bulk'}${row.original.isActive ? '' : ' · inactive'}`,
  },
]

/** /admin/resources: equipment and its categories. */
export function ResourcesPage() {
  usePageMeta({ title: 'Equipment' })
  const manages = usePermission('equipment.manage')
  const categories = useEquipmentCategories()
  const [q, setQ] = useState('')
  const [category, setCategory] = useState('')
  const [page, setPage] = useState(1)
  const [creating, setCreating] = useState(false)
  const equipment = useEquipmentList({
    page,
    pageSize: PAGE_SIZE,
    sort: 'name',
    ...(q.trim() ? { q: q.trim() } : {}),
    ...(category ? { category } : {}),
  })

  return (
    <>
      <PageHeader
        title="Equipment"
        description="Stock that events can book."
        actions={
          manages ? (
            <Button
              onClick={() => {
                setCreating(true)
              }}
            >
              <Plus aria-hidden="true" />
              New item
            </Button>
          ) : null
        }
      />
      <SectionTabs label="Resource screens" tabs={RESOURCE_TABS} />
      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="equipment-search">Search</Label>
          <Input
            id="equipment-search"
            type="search"
            placeholder="Name or SKU"
            value={q}
            onChange={(e) => {
              setQ(e.target.value)
              setPage(1)
            }}
          />
        </div>
        <SelectField
          label="Category"
          value={category}
          onChange={(e) => {
            setCategory(e.target.value)
            setPage(1)
          }}
        >
          <option value="">All categories</option>
          {categories.data?.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </SelectField>
      </div>
      <DataTable
        caption="Equipment"
        columns={columns}
        data={equipment.data?.items}
        isLoading={equipment.isPending}
        error={equipment.error}
        onRetry={() => void equipment.refetch()}
        emptyTitle="No equipment"
        getRowId={(row) => row.id}
        {...(equipment.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: equipment.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
      {manages ? <Categories /> : null}
      {creating ? (
        <NewItemDialog
          categories={categories.data ?? []}
          onClose={() => {
            setCreating(false)
          }}
        />
      ) : null}
    </>
  )
}

function Categories() {
  const categories = useEquipmentCategories()
  const create = useCreateEquipmentCategory()
  const update = useUpdateEquipmentCategory()
  const remove = useDeleteEquipmentCategory()
  const [name, setName] = useState('')
  const [renaming, setRenaming] = useState<{ id: string; name: string } | null>(null)

  return (
    <Section title="Categories">
      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={(e) => {
          e.preventDefault()
          if (!name.trim()) return
          void runMutation(create.mutateAsync({ name: name.trim() }), 'Category added').then((added) => {
            if (added) setName('')
          })
        }}
      >
        <FormField
          id="category-name"
          label="New category"
          value={name}
          maxLength={100}
          onChange={(e) => {
            setName(e.target.value)
          }}
        />
        <Button type="submit" variant="outline" disabled={create.isPending || !name.trim()}>
          Add category
        </Button>
      </form>
      {categories.isPending ? (
        <LoadingState />
      ) : categories.isError ? (
        <ErrorState error={categories.error} onRetry={() => void categories.refetch()} />
      ) : categories.data.length === 0 ? (
        <EmptyState title="No categories" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card text-sm">
          {categories.data.map((c) => (
            <li key={c.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2">
              {renaming?.id === c.id ? (
                <form
                  className="flex flex-wrap items-center gap-2"
                  onSubmit={(e) => {
                    e.preventDefault()
                    void runMutation(
                      update.mutateAsync({ id: c.id, input: { name: renaming.name.trim() } }),
                      'Category renamed',
                    ).then((ok) => {
                      if (ok) setRenaming(null)
                    })
                  }}
                >
                  <Input
                    aria-label={`New name for ${c.name}`}
                    value={renaming.name}
                    onChange={(e) => {
                      setRenaming({ id: c.id, name: e.target.value })
                    }}
                  />
                  <Button type="submit" size="sm">
                    Save
                  </Button>
                </form>
              ) : (
                <span>
                  {c.name} <span className="text-muted-foreground">({c.equipmentCount} items)</span>
                </span>
              )}
              <span className="flex gap-2">
                <Button
                  size="sm"
                  variant="ghost"
                  aria-label={`Rename ${c.name}`}
                  onClick={() => {
                    setRenaming({ id: c.id, name: c.name })
                  }}
                >
                  Rename
                </Button>
                <ConfirmDialog
                  title="Delete this category?"
                  description="Only a category without items can be deleted."
                  confirmLabel="Delete"
                  destructive
                  onConfirm={() => void runMutation(remove.mutateAsync({ id: c.id }), 'Category deleted')}
                  trigger={
                    <Button size="sm" variant="ghost" aria-label={`Delete ${c.name}`}>
                      Delete
                    </Button>
                  }
                />
              </span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

function NewItemDialog({ categories, onClose }: { categories: EquipmentCategory[]; onClose: () => void }) {
  const navigate = useNavigate()
  const create = useCreateEquipment()
  const [form, setForm] = useState({
    name: '',
    categoryId: categories[0]?.id ?? '',
    sku: '',
    dailyRate: '',
    quantity: '0',
    isSerialized: false,
  })
  const [error, setError] = useState<string>()
  const set = (key: keyof typeof form, value: string | boolean) => {
    setForm((f) => ({ ...f, [key]: value }))
  }

  const save = async () => {
    if (!form.name.trim() || !form.categoryId || !/^\d+(\.\d{1,2})?$/.test(form.dailyRate)) {
      setError('Give a name, a category and a daily rate such as 500 or 500.50.')
      return
    }
    if (!form.isSerialized && !/^\d+$/.test(form.quantity)) {
      setError('The starting stock must be a whole number.')
      return
    }
    try {
      const created = await create.mutateAsync({
        name: form.name.trim(),
        categoryId: form.categoryId,
        sku: form.sku.trim() || null,
        dailyRate: form.dailyRate,
        currency: 'LKR',
        isSerialized: form.isSerialized,
        isActive: true,
        ...(form.isSerialized ? {} : { initialQuantity: Number(form.quantity) }),
      })
      toast.success('Item created')
      await navigate(`/admin/resources/${created.id}`)
    } catch (failure) {
      const { title, detail } = describeError(failure)
      setError(detail ?? title)
    }
  }

  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>New equipment item</DialogTitle>
          <DialogDescription>Leave the SKU empty to have one suggested.</DialogDescription>
        </DialogHeader>
        <form
          noValidate
          className="flex flex-col gap-4"
          onSubmit={(e) => {
            e.preventDefault()
            void save()
          }}
        >
          <FormAlert message={error} />
          <FormField
            id="item-name"
            label="Name"
            value={form.name}
            onChange={(e) => {
              set('name', e.target.value)
            }}
          />
          <SelectField
            label="Category"
            value={form.categoryId}
            onChange={(e) => {
              set('categoryId', e.target.value)
            }}
          >
            {categories.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </SelectField>
          <FormField
            id="item-sku"
            label="SKU (optional)"
            value={form.sku}
            onChange={(e) => {
              set('sku', e.target.value)
            }}
          />
          <FormField
            id="item-rate"
            label="Daily rate (LKR)"
            inputMode="decimal"
            value={form.dailyRate}
            onChange={(e) => {
              set('dailyRate', e.target.value)
            }}
          />
          <div className="flex items-center gap-2">
            <Switch
              id="item-serialized"
              checked={form.isSerialized}
              onCheckedChange={(on) => {
                set('isSerialized', on)
              }}
            />
            <Label htmlFor="item-serialized">Track each unit by serial number</Label>
          </div>
          {form.isSerialized ? null : (
            <FormField
              id="item-quantity"
              label="Starting stock"
              inputMode="numeric"
              value={form.quantity}
              onChange={(e) => {
                set('quantity', e.target.value)
              }}
            />
          )}
          <DialogFooter>
            <Button type="submit" disabled={create.isPending}>
              Create item
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
