import { z } from 'zod'

const address = z.string().min(1).transform((value) => value.replace(/\/+$/, ''))
const configSchema = z.object({
  adminBaseAddress: address,
  cashierBaseAddress: address,
  baristaBaseAddress: address,
})

export type AppConfig = z.infer<typeof configSchema>

export function parseConfig(raw: unknown): AppConfig {
  const result = configSchema.safeParse(raw)
  if (!result.success) {
    const key = result.error.issues[0]?.path[0] ?? 'adminBaseAddress'
    throw new Error(`config.json: missing or invalid "${String(key)}"`)
  }
  return result.data
}

export async function loadConfig(fetchImpl: typeof fetch = fetch): Promise<AppConfig> {
  const response = await fetchImpl('/config.json', { cache: 'no-store' })
  if (!response.ok) throw new Error(`config.json: request failed (${response.status})`)
  return parseConfig(await response.json())
}
