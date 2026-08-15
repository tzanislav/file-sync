import type { ConnectedAgent, DiagnosticLogEntry } from '../types'

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? ''

export function getAgents(): Promise<ConnectedAgent[]> {
  return getJson<ConnectedAgent[]>('/api/agents')
}

export function getBackendLogs(): Promise<DiagnosticLogEntry[]> {
  return getJson<DiagnosticLogEntry[]>('/api/logs')
}

async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`)

  if (!response.ok) {
    throw new Error(`${path} returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<T>
}
