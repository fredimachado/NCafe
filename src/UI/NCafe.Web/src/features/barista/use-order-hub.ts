import { useEffect, useRef, useState } from 'react'
import { HttpTransportType, HubConnectionBuilder } from '@microsoft/signalr'
import { fromHubOrder, hubCanceledSchema, hubOrderSchema, type BaristaOrder } from './orders'

export type ConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

export function useOrderHub(baseAddress: string, handlers: {
  onOrder(order: BaristaOrder): void
  onCanceled(id: string): void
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

    connection.on('ReceiveOrder', (payload: unknown) => {
      if (disposed) return
      const result = hubOrderSchema.safeParse(payload)
      if (result.success) latestHandlers.current.onOrder(fromHubOrder(result.data))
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
      if (!disposed) setState('disconnected')
    })

    async function start() {
      if (disposed) return
      try {
        await connection.start()
        if (!disposed) setState('connected')
      } catch {
        if (disposed) return
        setState('disconnected')
        retry = setTimeout(start, 5_000)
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
