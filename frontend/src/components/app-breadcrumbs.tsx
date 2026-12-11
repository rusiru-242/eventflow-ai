import { Fragment } from 'react'
import { Link, useMatches } from 'react-router-dom'
import {
  Breadcrumb,
  BreadcrumbItem,
  BreadcrumbLink,
  BreadcrumbList,
  BreadcrumbPage,
  BreadcrumbSeparator,
} from '@/components/ui/breadcrumb'

/** Route `handle` used for breadcrumbs and titles. */
export interface RouteHandle {
  crumb?: string
}

function crumbOf(handle: unknown): string | undefined {
  if (typeof handle === 'object' && handle !== null && 'crumb' in handle && typeof handle.crumb === 'string') {
    return handle.crumb
  }
  return undefined
}

/** Breadcrumbs from the matched routes' `handle.crumb`. */
export function AppBreadcrumbs({ className }: { className?: string }) {
  const crumbs = useMatches()
    .map((match) => ({ label: crumbOf(match.handle), href: match.pathname }))
    .filter((crumb): crumb is { label: string; href: string } => Boolean(crumb.label))

  if (crumbs.length === 0) return null
  return (
    <Breadcrumb className={className}>
      <BreadcrumbList>
        {crumbs.map((crumb, index) => (
          <Fragment key={`${String(index)}-${crumb.label}`}>
            {index > 0 ? <BreadcrumbSeparator /> : null}
            <BreadcrumbItem>
              {index === crumbs.length - 1 ? (
                <BreadcrumbPage>{crumb.label}</BreadcrumbPage>
              ) : (
                <BreadcrumbLink asChild>
                  <Link to={crumb.href}>{crumb.label}</Link>
                </BreadcrumbLink>
              )}
            </BreadcrumbItem>
          </Fragment>
        ))}
      </BreadcrumbList>
    </Breadcrumb>
  )
}
