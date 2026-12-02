import { createContext, useContext } from 'react'
import type { AppConfig } from './config'

const ConfigContext = createContext<AppConfig | null>(null)
export const ConfigProvider = ConfigContext.Provider

// eslint-disable-next-line react-refresh/only-export-components
export function useConfig(): AppConfig {
  const config = useContext(ConfigContext)
  if (!config) throw new Error('useConfig must be used within ConfigProvider')
  return config
}
