import { THEMES, type ThemeId } from '~~/shared/constants'

export const useTheme = () => {
  const cookie = useCookie<ThemeId>('cadence-theme', { maxAge: 60 * 60 * 24 * 365, sameSite: 'lax', path: '/' })
  const current = computed<ThemeId>(() => (THEMES.some(t => t.id === cookie.value) ? cookie.value : 'light') as ThemeId)

  function set(theme: ThemeId) {
    cookie.value = theme
    if (import.meta.client) document.documentElement.setAttribute('data-theme', theme)
  }

  function init() {
    if (import.meta.client) document.documentElement.setAttribute('data-theme', current.value)
  }

  return { themes: THEMES, current, set, init }
}
