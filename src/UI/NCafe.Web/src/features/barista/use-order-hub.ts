import { useEffect, useRef, useState } from 'react'
import { HttpTransportType, HubConnectionBuilder } from '@microsoft/signalr'
import {
  fromHubOrder, hubCanceledSchema, hubCompletedSchema, hubOrderSchema, type BaristaOrder, type HubCompleted,
} from './orders'

export type ConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

export function useOrderHub(baseAddress: string, handlers: {
  onOrder(order: BaristaOrder): void
  /** A screen started a ticket, this page's own starts included: its copy at the start's version. */
  onStarted(order: BaristaOrder): void
  /** A screen completed a ticket, this page's own completions included. */
  onCompleted(completed: HubCompleted): void
  onCanceled(id: string): void
  /** After an automatic reconnect or a restart after close; reloads even while the tab is hidden. */
  onReconnected(): void
}): ConnectionState {
  const [state, setState] = useState<ConnectionState>('connecting')
  const latestHandlers = useRef(handlers)

  useEffect(() => {
    latestHandlers.current = handlers
  }, [handlers])

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl(`${baseAddress}/orderHub`, {
        // With AddRedisBackplane and no affinity, negotiate and the WebSocket could reach different instances.
        skipNegotiation: true,
        transport: HttpTransportType.WebSockets,
        withCredentials: false,
      })
      .withAutomaticReconnect()
      .build()
    let disposed = false
    let retry: ReturnType<typeof setTimeout> | undefined
    let connectedOnce = false

    connection.on('ReceiveOrder', (payload: unknown) => {
      if (disposed) return
      const result = hubOrderSchema.safeParse(payload)
      if (result.success) latestHandlers.current.onOrder(fromHubOrder(result.data))
    })
    connection.on('OrderStarted', (payload: unknown) => {
      if (disposed) return
      const result = hubOrderSchema.safeParse(payload)
      if (result.success) latestHandlers.current.onStarted(fromHubOrder(result.data))
    })
    connection.on('OrderCompleted', (payload: unknown) => {
      if (disposed) return
      const result = hubCompletedSchema.safeParse(payload)
      if (result.success) latestHandlers.current.onCompleted(result.data)
    })
    connection.on('OrderCanceled', (payload: unknown) => {
      if (disposed) return
      const result = hubCanceledSchema.safeParse(payload)
      if (result.success) latestHandlers.current.onCanceled(result.data.id)
    })
    connection.onreconnecting(() => {
      if (!disposed) setState('reconnecting')
    })
    connection.onreconnected(() => {
      if (disposed) return
      setState('connected')
      latestHandlers.current.onReconnected()
    })
    connection.onclose(() => {
      if (disposed) return
      setState('disconnected')
      // withAutomaticReconnect stops after its last delay (DefaultReconnectPolicy.ts:7); keep trying as on the first start.
      scheduleStart()
    })

    // One pending start at a time, whichever of a failed start or a close asked for it.
    function scheduleStart() {
      clearTimeout(retry)
      retry = setTimeout(start, 5_000)
    }

    async function start() {
      if (disposed) return
      try {
        await connection.start()
        if (disposed) return
        setState('connected')
        // A restart after close missed what the hub sent meanwhile. The first start is covered by the board's reconcile.
        if (connectedOnce) latestHandlers.current.onReconnected()
        connectedOnce = true
      } catch {
        if (disposed) return
        setState('disconnected')
        scheduleStart()
      }
    }

    // StrictMode disposes its first effect before the queued start runs.
    queueMicrotask(() => void start())
    return () => {
      disposed = true
      clearTimeout(retry)
      void connection.stop()
    }
  }, [baseAddress])

  return state
}
