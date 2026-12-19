export default defineNuxtRouteMiddleware(async () => {
  const auth = useAuth()
  if (!auth.ready.value) await auth.refresh()
  if (auth.user.value) return navigateTo('/dashboard')
})
