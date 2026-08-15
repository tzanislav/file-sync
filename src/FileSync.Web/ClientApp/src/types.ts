export type AgentConnectionState = 'Connected' | 'Disconnected'

export interface ConnectedAgent {
  storageNodeId: string
  agentName: string
  connectionId: string | null
  connectionState: AgentConnectionState
  connectedUtc: string | null
  disconnectedUtc: string | null
  disconnectReason: string | null
}

export interface DiagnosticLogEntry {
  timestampUtc: string
  level: string
  component: string
  message: string
}
