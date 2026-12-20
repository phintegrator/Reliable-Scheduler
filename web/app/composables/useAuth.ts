import { can as roleCan } from '~~/shared/constants'

export const useAuth = () => {
  const user = useState<any | null>('cadence:user', () => null)
  const workspaces = useState<any[]>('cadence:workspaces', () => [])
  const ready = useState<boolean>('cadence:auth-ready', () => false)
  const activeId = useCookie<string>('cadence_workspace', { maxAge: 60 * 60 * 24 * 365, sameSite: 'lax', path: '/' })
  const activeWorkspace = computed(() => workspaces.value.find(w => w.id === activeId.value) || workspaces.value[0] || null)
  const activeRole = computed(() => activeWorkspace.value?.role || 'VIEWER')

  function can(permission: string) {
    if (!activeWorkspace.value) return false
    return roleCan(activeRole.value, permission)
  }

  async function refresh() {
    try {
      const requestHeaders = import.meta.server ? useRequestHeaders(['cookie']) : undefined
      const data = await $fetch<{ user: any; workspaces: any[] }>('/api/auth/me', { headers: requestHeaders })
      user.value = data.user
      workspaces.value = data.workspaces || []
      if (!data.workspaces?.some((w: any) => w.id === activeId.value)) {
        activeId.value = data.workspaces?.[0]?.id || ''
      }
      return data
    } catch {
      user.value = null
      workspaces.value = []
      return null
    } finally {
      ready.value = true
    }
  }

  async function login(email: string, password: string, remember = true) {
    const result = await $fetch<any>('/api/auth/login', { method: 'POST', body: { email, password, remember } })
    activeId.value = result.workspaceId || ''
    await refresh()
    return result
  }

  async function register(payload: { name: string; email: string; password: string; workspaceName?: string }) {
    const result = await $fetch<any>('/api/auth/register', { method: 'POST', body: payload })
    activeId.value = result.workspaceId || ''
    await refresh()
    return result
  }

  async function logout() {
    await $fetch('/api/auth/logout', { method: 'POST' }).catch(() => {})
    user.value = null
    workspaces.value = []
    activeId.value = ''
    await navigateTo('/login')
  }

  function selectWorkspace(id: string) {
    activeId.value = id
  }

  return { user, workspaces, ready, activeId, activeWorkspace, activeRole, can, refresh, login, register, logout, selectWorkspace }
}
