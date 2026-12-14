import { useEffect, useRef, useState } from 'react'
import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { supportKeys, type ConversationSummary, type SupportMessage } from './api'

type Typing = { conversationId: number; name: string; at: number }

/** Short tone made in the browser: no audio file to download. */
function beep() {
  try {
    const context = new AudioContext()
    const oscillator = context.createOscillator()
    const gain = context.createGain()
    oscillator.frequency.value = 880
    gain.gain.setValueAtTime(0.15, context.currentTime)
    gain.gain.exponentialRampToValueAtTime(0.001, context.currentTime + 0.4)
    oscillator.connect(gain).connect(context.destination)
    oscillator.start()
    oscillator.stop(context.currentTime + 0.4)
    oscillator.onended = () => void context.close()
  } catch {
    // no audio available: the badge on the queue still shows the new chat
  }
}

/**
 * Real time for the support page (REQ-SUP-018, D-099): refreshes lists and conversations, plays a sound and shows a
 * browser notification when a customer writes in a conversation nobody has taken yet.
 */
export function useSupportRealtime(enabled: boolean) {
  const queryClient = useQueryClient()
  const me = useCurrentUser().data
  const [typing, setTyping] = useState<Typing[]>([])
  const [connected, setConnected] = useState(false)
  const meId = useRef(me?.id)
  const connectionRef = useRef<HubConnection | null>(null)
  const lastTyping = useRef(0)
  useEffect(() => { meId.current = me?.id }, [me?.id])

  useEffect(() => {
    if (!enabled) return
    const connection = new HubConnectionBuilder().withUrl('/hubs/support').withAutomaticReconnect().configureLogging(LogLevel.Warning).build()

    connection.on('messageAdded', ({ conversation, message }: { conversation: ConversationSummary; message: SupportMessage }) => {
      void queryClient.invalidateQueries({ queryKey: ['support', 'list'] })
      void queryClient.invalidateQueries({ queryKey: supportKeys.messages(conversation.id) })
      void queryClient.invalidateQueries({ queryKey: supportKeys.detail(conversation.id) })
      setTyping((t) => t.filter((x) => x.conversationId !== conversation.id))
      const forMe = !conversation.assigneeStaffUserId || conversation.assigneeStaffUserId === meId.current
      if (message.kind === 'Customer' && forMe) {
        beep()
        if ('Notification' in window && Notification.permission === 'granted' && document.visibilityState !== 'visible') {
          const notice = new Notification(`${conversation.requesterName} · #${conversation.id}`, { body: message.body.slice(0, 140), tag: `support-${conversation.id}` })
          notice.onclick = () => { window.focus(); window.location.assign(`/assistenza/${conversation.id}`) }
        }
      }
    })
    connection.on('conversationUpdated', (conversation: ConversationSummary) => {
      void queryClient.invalidateQueries({ queryKey: ['support', 'list'] })
      void queryClient.invalidateQueries({ queryKey: supportKeys.detail(conversation.id) })
    })
    connection.on('agentTyping', ({ conversationId, name }: { conversationId: number; name: string }) => {
      setTyping((t) => [...t.filter((x) => x.conversationId !== conversationId), { conversationId, name, at: Date.now() }])
    })
    connection.onreconnected(() => {
      setConnected(true)
      void queryClient.invalidateQueries({ queryKey: supportKeys.all })
    })
    connection.onreconnecting(() => setConnected(false))
    connection.onclose(() => setConnected(false))
    connection.start().then(() => setConnected(true), () => setConnected(false))

    // "sta rispondendo" fades after 6 seconds without news
    const timer = window.setInterval(() => setTyping((t) => t.filter((x) => Date.now() - x.at < 6000)), 2000)
    connectionRef.current = connection
    return () => {
      window.clearInterval(timer)
      connectionRef.current = null
      void connection.stop()
    }
  }, [enabled, queryClient])

  /** Tell colleagues (and the customer) that I am writing: at most every 3 seconds. */
  const notifyTyping = (conversationId: number) => {
    if (Date.now() - lastTyping.current < 3000) return
    lastTyping.current = Date.now()
    void connectionRef.current?.invoke('Typing', conversationId).catch(() => undefined)
  }

  return { typing, connected, notifyTyping }
}
