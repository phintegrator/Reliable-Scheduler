export const useApi = () => {
  const auth = useAuth()
  const toast = useToast()

  function headers(extra: Record<string, string> = {}) {
    const h: Record<string, string> = { ...extra }
    if (auth.activeId.value) h['x-workspace-id'] = auth.activeId.value
    return h
  }

  async function request<T = any>(path: string, options: any = {}): Promise<T> {
    const merged = headers(options.headers || {})
    if (import.meta.server) Object.assign(merged, useRequestHeaders(['cookie']))
    try {
      return await $fetch<T>(path, {
        ...options,
        headers: merged,
      })
    } catch (error: any) {
      const message = error?.data?.statusMessage || error?.statusMessage || error?.message || 'Something went wrong'
      if (import.meta.client) toast.error(message)
      throw error
    }
  }

  const get = <T = any>(path: string, query?: any) => request<T>(path, { method: 'GET', query })
  const post = <T = any>(path: string, body?: any) => request<T>(path, { method: 'POST', body })
  const patch = <T = any>(path: string, body?: any) => request<T>(path, { method: 'PATCH', body })
  const del = <T = any>(path: string) => request<T>(path, { method: 'DELETE' })

  return { request, get, post, patch, del }
}
