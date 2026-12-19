export type ToastKind = 'success' | 'error' | 'info' | 'warning'

export const useToast = () => {
  const items = useState<{ id: number; message: string; kind: ToastKind }[]>('cadence:toasts', () => [])

  function push(message: string, kind: ToastKind = 'info') {
    const id = Date.now() + Math.floor(Math.random() * 1000)
    items.value = [...items.value, { id, message, kind }]
    setTimeout(() => dismiss(id), 4800)
    return id
  }

  function dismiss(id: number) {
    items.value = items.value.filter(t => t.id !== id)
  }

  return {
    items,
    push,
    dismiss,
    success: (m: string) => push(m, 'success'),
    error: (m: string) => push(m, 'error'),
    info: (m: string) => push(m, 'info'),
    warning: (m: string) => push(m, 'warning'),
  }
}
