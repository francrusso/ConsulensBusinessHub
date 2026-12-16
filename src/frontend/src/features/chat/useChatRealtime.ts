import { useEffect, useRef, useState } from 'react'
import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { chatKeys, type ChatMessage } from './api'

type Typing = { channelId: string; staffUserId: string; name: string; at: number }

/**
 * Real time of the chat (REQ-PRJ-303): the server sends each event only to whoever may read the channel (SECURITY §17.1);
 * here it only refreshes what is on screen.
 */
export function useChatRealtime(enabled: boolean) {
  const queryClient = useQueryClient()
  const [typing, setTyping] = useState<Typing[]>([])
  const connectionRef = useRef<HubConnection | null>(null)
  const lastTyping = useRef(0)

  useEffect(() => {
    if (!enabled) return
    const connection = new HubConnectionBuilder().withUrl('/hubs/chat').withAutomaticReconnect().configureLogging(LogLevel.Warning).build()
    const refreshMessage = (m: ChatMessage) => {
      void queryClient.invalidateQueries({ queryKey: chatKeys.messages(m.channelId) })
      if (m.parentMessageId) void queryClient.invalidateQueries({ queryKey: chatKeys.thread(m.channelId, m.parentMessageId) })
      if (m.pinned) void queryClient.invalidateQueries({ queryKey: chatKeys.pins(m.channelId) })
    }
    connection.on('message', (m: ChatMessage) => {
      refreshMessage(m)
      setTyping((t) => t.filter((x) => !(x.channelId === m.channelId && x.staffUserId === m.author.staffUserId)))
      void queryClient.invalidateQueries({ queryKey: chatKeys.channels })
      void queryClient.invalidateQueries({ queryKey: chatKeys.unread })
    })
    connection.on('messageUpdated', refreshMessage)
    const refreshChannel = (m: { channelId: string }) => {
      void queryClient.invalidateQueries({ queryKey: chatKeys.messages(m.channelId) })
      void queryClient.invalidateQueries({ queryKey: ['chat', 'thread', m.channelId] })
      void queryClient.invalidateQueries({ queryKey: chatKeys.pins(m.channelId) })
    }
    connection.on('messageDeleted', refreshChannel)
    connection.on('reaction', refreshChannel)
    connection.on('read', () => {
      void queryClient.invalidateQueries({ queryKey: chatKeys.channels })
      void queryClient.invalidateQueries({ queryKey: chatKeys.unread })
    })
    connection.on('channelUpdated', () => {
      void queryClient.invalidateQueries({ queryKey: chatKeys.channels })
      void queryClient.invalidateQueries({ queryKey: chatKeys.browse })
    })
    connection.on('typing', (t: { channelId: string; staffUserId: string; name: string }) =>
      setTyping((all) => [...all.filter((x) => !(x.channelId === t.channelId && x.staffUserId === t.staffUserId)), { ...t, at: Date.now() }]))
    connection.onreconnected(() => void queryClient.invalidateQueries({ queryKey: chatKeys.all }))
    connectionRef.current = connection
    void connection.start().catch(() => undefined)
    const sweep = window.setInterval(() => setTyping((t) => t.filter((x) => Date.now() - x.at < 5000)), 2000)
    return () => {
      window.clearInterval(sweep)
      connectionRef.current = null
      void connection.stop()
    }
  }, [enabled, queryClient])

  /** At most once every 3 seconds while typing. */
  const sendTyping = (channelId: string) => {
    if (Date.now() - lastTyping.current < 3000) return
    lastTyping.current = Date.now()
    void connectionRef.current?.invoke('Typing', channelId).catch(() => undefined)
  }

  return { typing, sendTyping }
}
