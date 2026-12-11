import { useQueryClient } from '@tanstack/react-query'
import { Check, LogOut, LogOutIcon, UserRound, UserRoundCog } from 'lucide-react'
import { Link, useNavigate } from 'react-router-dom'
import { accessiblePortals, type PortalId } from '@/app/navigation'
import { Avatar, AvatarFallback } from '@/components/ui/avatar'
import { Button } from '@/components/ui/button'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { logout } from '@/features/auth/api'
import { useCurrentUser, usePermissions } from '@/features/auth/session'

function initials(first: string, last: string): string {
  return `${first.charAt(0)}${last.charAt(0)}`.toUpperCase() || '?'
}

interface UserMenuProps {
  /** The portal being shown, marked in the switcher. */
  currentPortal?: PortalId
}

/**
 * Account menu: who is signed in, profile and account links, a switcher with only the portals the user can
 * open, and sign out (this device or everywhere).
 */
export function UserMenu({ currentPortal }: UserMenuProps) {
  const { data: me } = useCurrentUser()
  const granted = usePermissions()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  if (!me) return null

  const portals = accessiblePortals(granted)
  const profileHref = currentPortal === 'organizer' ? '/organizer/profile' : '/app/profile'

  const signOut = async (everywhere: boolean) => {
    try {
      await logout(everywhere)
    } catch {
      // The local session is cleared regardless.
    } finally {
      queryClient.clear()
      await navigate('/login')
    }
  }

  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="h-9 gap-2 px-1.5">
          {/* The name contains the visible first name (WCAG 2.5.3); the initials are decoration. */}
          <span className="sr-only">Account menu</span>
          <Avatar className="size-7" aria-hidden="true">
            <AvatarFallback className="bg-accent text-xs font-medium text-accent-foreground">
              {initials(me.firstName, me.lastName)}
            </AvatarFallback>
          </Avatar>
          <span className="hidden max-w-32 truncate text-sm font-medium md:inline">{me.firstName}</span>
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-64">
        <DropdownMenuLabel className="flex flex-col gap-0.5">
          <span className="truncate">
            {me.firstName} {me.lastName}
          </span>
          <span className="truncate text-xs font-normal text-muted-foreground">{me.email}</span>
        </DropdownMenuLabel>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuItem asChild>
            <Link to={profileHref}>
              <UserRound aria-hidden="true" />
              Profile
            </Link>
          </DropdownMenuItem>
          <DropdownMenuItem asChild>
            <Link to="/me">
              <UserRoundCog aria-hidden="true" />
              My account
            </Link>
          </DropdownMenuItem>
        </DropdownMenuGroup>
        {portals.length > 1 ? (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuLabel className="text-xs font-normal text-muted-foreground">Switch portal</DropdownMenuLabel>
            <DropdownMenuGroup>
              {portals.map((portal) => (
                <DropdownMenuItem key={portal.id} asChild>
                  <Link to={portal.basePath} aria-current={portal.id === currentPortal ? 'page' : undefined}>
                    <Check aria-hidden="true" className={portal.id === currentPortal ? undefined : 'invisible'} />
                    {portal.label} portal
                  </Link>
                </DropdownMenuItem>
              ))}
            </DropdownMenuGroup>
          </>
        ) : null}
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => void signOut(false)}>
          <LogOut aria-hidden="true" />
          Sign out
        </DropdownMenuItem>
        <DropdownMenuItem onSelect={() => void signOut(true)}>
          <LogOutIcon aria-hidden="true" />
          Sign out everywhere
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
