import { db } from '../../utils/db'
import { getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) return { user: null }
  const memberships = await db.membership.findMany({
    where: { userId: user.id },
    include: { workspace: { include: { subscription: true } } },
    orderBy: { createdAt: 'asc' },
  })
  return {
    user: {
      id: user.id,
      name: user.name,
      email: user.email,
      avatarColor: user.avatarColor,
      bio: user.bio,
      emailVerifiedAt: user.emailVerifiedAt,
      emailVerified: Boolean(user.emailVerifiedAt),
      emailNotifications: user.emailNotifications,
      digestNotifications: user.digestNotifications,
      weeklyNotifications: user.weeklyNotifications,
      quotaNotifications: user.quotaNotifications,
    },
    workspaces: memberships.map(m => ({
      id: m.workspaceId,
      name: m.workspace.name,
      slug: m.workspace.slug,
      description: m.workspace.description,
      plan: m.workspace.plan,
      role: m.role,
      subscription: m.workspace.subscription,
    })),
  }
})
