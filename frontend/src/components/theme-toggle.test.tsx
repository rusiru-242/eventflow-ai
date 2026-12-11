import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { ThemeToggle } from '@/components/theme-toggle'
import { THEME_STORAGE_KEY, useThemeStore } from '@/lib/theme'

afterEach(() => {
  useThemeStore.getState().setPreference('system')
  document.documentElement.classList.remove('dark')
})

describe('ThemeToggle', () => {
  it('applies the chosen theme and remembers it on this device', async () => {
    const user = userEvent.setup()
    render(<ThemeToggle />)
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull()

    await user.click(screen.getByRole('button', { name: 'Theme' }))
    await user.click(await screen.findByRole('menuitemradio', { name: 'Dark' }))
    expect(document.documentElement).toHaveClass('dark')
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark')

    await user.click(screen.getByRole('button', { name: 'Theme' }))
    await user.click(await screen.findByRole('menuitemradio', { name: 'Light' }))
    expect(document.documentElement).not.toHaveClass('dark')
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('light')

    await user.click(screen.getByRole('button', { name: 'Theme' }))
    await user.click(await screen.findByRole('menuitemradio', { name: 'System' }))
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull()
  })
})
