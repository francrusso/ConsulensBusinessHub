import { useQuery } from '@tanstack/react-query'
import { apiGet } from '@/lib/api'

/** Shapes of the internal chat (REQ-PRJ-301…306, API "Progetti completi, terzo rilascio"). */
export type ChatPerson = { staffUserId: string; name: string }
export type ChannelKind = 'General' | 'Space' | 'Project' | 'Free' | 'Direct'
export type ChatChannel = {
  id: string; kind: ChannelKind; name: string; spaceId: string | null; projectId: number | null; isPrivate: boolean; isMember: boolean; isAdmin: boolean
  muted: boolean; unread: number; mentioned: boolean; lastMessageAt: string | null; archived: boolean; members: ChatPerson[]; version: number
}
export type ChatReaction = { emoji: string; count: number; mine: boolean }
export type ChatAttachment = { id: string; fileName: string; sizeBytes: number; scanStatus: string }
export type ChatMessage = {
  id: number; channelId: string; parentMessageId: number | null; author: ChatPerson; body: string; mentions: string[]; mentionsChannel: boolean
  createdAt: string; editedAt: string | null; deleted: boolean; taskId: number | null; replyCount: number; lastReplyAt: string | null
  reactions: ChatReaction[]; attachments: ChatAttachment[]; pinned: boolean; version: number
}
export type ChatMessagePage = { items: ChatMessage[]; hasMore: boolean }
export type ChatSearchHit = { message: ChatMessage; channelName: string }

export const chatKeys = {
  all: ['chat'] as const,
  channels: ['chat', 'channels'] as const,
  unread: ['chat', 'unread'] as const,
  browse: ['chat', 'browse'] as const,
  messages: (channelId: string) => ['chat', 'messages', channelId] as const,
  thread: (channelId: string, parentId: number) => ['chat', 'thread', channelId, parentId] as const,
  pins: (channelId: string) => ['chat', 'pins', channelId] as const,
  search: (q: string) => ['chat', 'search', q] as const,
}

export const useChannels = () => useQuery({ queryKey: chatKeys.channels, queryFn: ({ signal }) => apiGet<ChatChannel[]>('/chat/channels', signal) })

export const useChatUnread = (enabled: boolean) =>
  useQuery({ queryKey: chatKeys.unread, enabled, refetchInterval: 60_000, queryFn: ({ signal }) => apiGet<{ count: number }>('/chat/unread', signal) })

export const useBrowseChannels = (enabled: boolean) =>
  useQuery({ queryKey: chatKeys.browse, enabled, queryFn: ({ signal }) => apiGet<ChatChannel[]>('/chat/channels/browse', signal) })

export const useMessages = (channelId: string | undefined) =>
  useQuery({
    queryKey: chatKeys.messages(channelId ?? ''), enabled: !!channelId,
    queryFn: ({ signal }) => apiGet<ChatMessagePage>(`/chat/channels/${channelId}/messages?limit=100`, signal),
  })

export const useThread = (channelId: string | undefined, parentId: number | undefined) =>
  useQuery({
    queryKey: chatKeys.thread(channelId ?? '', parentId ?? 0), enabled: !!channelId && !!parentId,
    queryFn: ({ signal }) => apiGet<ChatMessagePage>(`/chat/channels/${channelId}/messages?thread=${parentId}&limit=100`, signal),
  })

export const usePins = (channelId: string | undefined, enabled: boolean) =>
  useQuery({ queryKey: chatKeys.pins(channelId ?? ''), enabled: !!channelId && enabled, queryFn: ({ signal }) => apiGet<ChatMessage[]>(`/chat/channels/${channelId}/pins`, signal) })

export const useChatSearch = (q: string) =>
  useQuery({ queryKey: chatKeys.search(q), enabled: q.trim().length >= 2, queryFn: ({ signal }) => apiGet<ChatSearchHit[]>(`/chat/search?q=${encodeURIComponent(q)}`, signal) })

/** Name of a channel as its member sees it: a direct conversation is named after the others. */
export function channelTitle(c: ChatChannel, meId: string | undefined) {
  if (c.kind !== 'Direct') return c.name
  return c.members.filter((m) => m.staffUserId !== meId).map((m) => m.name).join(', ') || 'Solo tu'
}

/** "@Name" typed in the composer becomes the server's mention markup "<@id>" (B.20). */
export function toMarkup(text: string, picked: ChatPerson[]) {
  let out = text
  for (const p of [...picked].sort((a, b) => b.name.length - a.name.length)) out = out.split(`@${p.name}`).join(`<@${p.staffUserId}>`)
  return out
}

/** And back, to edit a message. */
export function fromMarkup(body: string, people: Map<string, string>) {
  return body.replace(/<@([0-9a-f-]{36})>/gi, (_, id: string) => `@${people.get(id.toLowerCase()) ?? 'persona'}`)
}

export const formatSize = (bytes: number) => bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`
