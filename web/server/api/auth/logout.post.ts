import { destroySession, getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  await destroySession(event)
  return { ok: true, user: await getUser(event) }
})
