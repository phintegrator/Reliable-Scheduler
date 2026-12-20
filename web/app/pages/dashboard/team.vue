<script setup lang="ts">
import { Plus, Users, Mail, Trash2, Crown, Shield, UserRound, Eye, Copy, Check, Clock3, UserPlus } from '@lucide/vue'
import { ROLES } from '~~/shared/constants'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Team' })
useHead({ title: 'Team' })
const api = useApi()
const toast = useToast()
const auth = useAuth()
const wsId = computed(() => auth.activeId.value)
const { data, pending, refresh } = await useAsyncData<any[]>('members', () => api.get(`/api/workspaces/${wsId.value}/members`), { watch: [wsId] })
const { data: invites, refresh: refreshInvites } = await useAsyncData<any[]>('invites', () => api.get(`/api/workspaces/${wsId.value}/invites`), { watch: [wsId] })
const modal = ref(false)
const email = ref('')
const role = ref('MEMBER')
const inviteUrl = ref('')
const copied = ref(false)
const roleIcons: any = { OWNER: Crown, ADMIN: Shield, MEMBER: UserRound, VIEWER: Eye }

async function invite() {
  try {
    const result = await api.post<any>(`/api/workspaces/${wsId.value}/invites`, { email: email.value, role: role.value })
    inviteUrl.value = result.url
    email.value = ''
    await Promise.all([refresh(), refreshInvites()])
    toast.success('Invitation created')
  } catch {}
}
async function changeRole(userId: string, newRole: string) {
  try {
    await api.patch(`/api/workspaces/${wsId.value}/members`, { userId, role: newRole })
    toast.success('Role updated')
    await refresh()
  } catch {}
}
async function remove(userId: string) {
  try {
    await api.del(`/api/workspaces/${wsId.value}/members/${userId}`)
    toast.success('Member removed')
    await refresh()
  } catch {}
}
async function revokeInvite(id: string) {
  try {
    await api.del(`/api/workspaces/${wsId.value}/invites/${id}`)
    toast.success('Invitation revoked')
    await refreshInvites()
  } catch {}
}
async function copyUrl(url: string) {
  await navigator.clipboard?.writeText(url)
  copied.value = true
  toast.success('Invite link copied')
  setTimeout(() => { copied.value = false }, 1800)
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Collaboration" title="Team" subtitle="The people who can see and run your schedules.">
      <template #actions><button v-if="auth.can('member:update')" class="btn btn-primary btn-sm gap-2" @click="modal = true; inviteUrl = ''"><UserPlus :size="16" /> Invite member</button></template>
    </PageHeader>

    <div class="grid gap-5 lg:grid-cols-3">
      <div class="card border border-base-200 bg-base-100 lg:col-span-2">
        <div class="card-body p-0">
          <div class="flex items-center justify-between px-5 pt-5"><div><h2 class="card-title text-lg">Members</h2><p class="text-xs text-base-content/50">{{ data?.length || 0 }} people in this workspace</p></div><Users :size="20" class="text-primary" /></div>
          <div v-if="pending && !data" class="space-y-2 p-5"><div v-for="n in 4" :key="n" class="skeleton h-14 rounded-xl" /></div>
          <div v-else class="overflow-x-auto">
            <table class="table table-sm">
              <thead><tr><th>Member</th><th>Role</th><th>Joined</th><th /></tr></thead>
              <tbody>
                <tr v-for="m in data || []" :key="m.id">
                  <td><div class="flex items-center gap-3"><UserAvatar :name="m.user.name" :color="m.user.avatarColor" :size="36" squircle /><div><div class="text-sm font-semibold">{{ m.user.name }}</div><div class="text-[11px] text-base-content/45">{{ m.user.email }}</div></div></div></td>
                  <td>
                    <select v-if="m.role !== 'OWNER' && auth.can('member:update')" :value="m.role" class="select select-xs select-ghost" @change="changeRole(m.userId, ($event.target as HTMLSelectElement).value)"><option v-for="r in ROLES.filter(r => r !== 'OWNER')" :key="r">{{ r }}</option></select>
                    <span v-else class="badge badge-sm gap-1" :class="m.role === 'OWNER' ? 'badge-primary' : 'badge-ghost'"><component :is="roleIcons[m.role] || UserRound" :size="12" />{{ titleCase(m.role) }}</span>
                  </td>
                  <td class="text-xs text-base-content/50">{{ formatDate(m.createdAt, false) }}</td>
                  <td><button v-if="m.role !== 'OWNER' && auth.can('member:delete')" class="btn btn-ghost btn-sm btn-circle text-error" @click="remove(m.userId)"><Trash2 :size="15" /></button></td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>

      <div class="space-y-5">
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h3 class="card-title text-base">Roles & permissions</h3>
            <div class="mt-2 space-y-2">
              <div v-for="r in ROLES" :key="r" class="rounded-xl bg-base-200/50 p-3"><div class="flex items-center gap-2 text-sm font-bold"><component :is="roleIcons[r]" :size="15" /> {{ titleCase(r) }}</div><p class="mt-1 text-[11px] leading-relaxed text-base-content/50">{{ { OWNER: 'Full control, billing and workspace deletion.', ADMIN: 'Manage jobs, alerts, keys and members.', MEMBER: 'Create and edit jobs, view runs.', VIEWER: 'Read-only access to everything.' }[r] }}</p></div>
            </div>
          </div>
        </div>
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body"><div class="flex items-center gap-2"><Mail :size="18" class="text-secondary" /><h3 class="card-title text-base">Pending invites</h3></div>
            <div v-if="!invites?.filter(i => !i.acceptedAt).length" class="py-3 text-sm text-base-content/50">No pending invitations.</div>
            <div v-for="i in invites?.filter(i => !i.acceptedAt) || []" :key="i.id" class="flex items-center justify-between gap-2 border-b border-base-200 py-2 text-xs last:border-0"><span class="min-w-0 flex-1 truncate">{{ i.email }}</span><span class="badge badge-ghost badge-sm">{{ titleCase(i.role) }}</span><button v-if="auth.can('member:update')" class="btn btn-ghost btn-xs btn-circle text-error tooltip tooltip-left" data-tip="Revoke invitation" @click="revokeInvite(i.id)"><Trash2 :size="13" /></button></div>
          </div>
        </div>
      </div>
    </div>

    <dialog class="modal" :class="{ 'modal-open': modal }">
      <div class="modal-box max-w-md">
        <h3 class="text-xl font-extrabold">Invite a teammate</h3>
        <p class="mt-1 text-sm text-base-content/50">They'll get a link to join this workspace.</p>
        <div v-if="inviteUrl" class="alert alert-success mt-4 text-sm"><Check :size="17" /> Invite created.<div class="join mt-2 w-full"><input :value="inviteUrl" readonly class="input input-xs join-item w-full font-mono" /><button class="btn btn-xs join-item btn-primary" @click="copyUrl(inviteUrl)"><component :is="copied ? Check : Copy" :size="13" /></button></div></div>
        <form v-else class="mt-4 space-y-3" @submit.prevent="invite">
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Email address</span><input v-model="email" type="email" class="input" placeholder="teammate@company.com" required /></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Role</span><select v-model="role" class="select"><option v-for="r in ROLES.filter(r => r !== 'OWNER')" :key="r">{{ r }}</option></select></label>
          <div class="modal-action"><button type="button" class="btn btn-ghost" @click="modal = false">Close</button><button class="btn btn-primary" type="submit"><Mail :size="15" /> Send invite</button></div>
        </form>
      </div>
    </dialog>
  </div>
</template>
