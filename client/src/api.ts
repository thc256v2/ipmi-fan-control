export type ConnectionState = 'Unknown' | 'Connected' | 'Disconnected' | 'Stale' | 'Error' | number
export type WriteCapability = 'ReadOnly' | 'VerifiedWrite' | number

export interface WarningDto {
  code: string
  message: string
  severity: string
}

export interface FleetServer {
  id: string
  name: string
  model?: string
  vendor?: string
  bmcType?: string
  firmwareVersion?: string
  connectionState: ConnectionState
  writeCapability: WriteCapability
  activeProfileLabel?: string
  hottestSensorLabel?: string
  hottestSensorC?: number
  inletC?: number
  highestFanRpm?: number
  lastSuccessfulPollUtc?: string
  isStale: boolean
  warnings: WarningDto[]
}

export interface SensorDto {
  name: string
  kind: number
  value?: number
  unit?: string
  health: number
  rawStatus?: string
  observedUtc: string
}

export interface CapabilityDto {
  name: string
  supported: boolean
  source: number
  detail?: string
  determinedUtc: string
}

export interface ProfileDto {
  id: string
  label: string
  description?: string
  isOemAutomatic: boolean
  isRestoreOemAction: boolean
}

export interface ServerDetail {
  id: string
  name: string
  bmcHost: string
  vendor?: string
  model?: string
  bmcType?: string
  firmwareVersion?: string
  serviceTag?: string
  connectionState: ConnectionState
  writeCapability: WriteCapability
  activeProfileId?: string
  activeProfileLabel?: string
  lastSuccessfulPollUtc?: string
  isStale: boolean
  lastError?: string
  limitsVerified: boolean
  sensorMappingsVerified: boolean
  inletWarnC?: number
  inletCritC?: number
  cpuWarnC?: number
  cpuCritC?: number
  staleAfterSeconds: number
  verificationWindowSeconds: number
  preferredTransport: number
  useRedfishForProfiles: boolean
  sensors: SensorDto[]
  capabilities: CapabilityDto[]
  availableProfiles: ProfileDto[]
  warnings: WarningDto[]
}

export interface HistoryPoint {
  observedUtc: string
  sensorName: string
  kind: number
  value?: number
  unit?: string
}

export interface AuditDto {
  id: string
  requestedProfileLabel: string
  previousProfileLabel?: string
  verifiedProfileLabel?: string
  status: number
  message?: string
  rollbackAttempted: boolean
  rollbackConfirmed: boolean
  startedUtc: string
  completedUtc?: string
}

export interface SetupStatus {
  ipmitoolFound: boolean
  ipmitoolPath?: string
  ipmitoolVersion?: string
  defaultTransport: string
  bindAddress: string
  port: number
  databasePath: string
  serverCount: number
}

async function json<T>(res: Response): Promise<T> {
  if (!res.ok) {
    let message = res.statusText
    try {
      const body = await res.json()
      message = body.error ?? message
    } catch {
      /* ignore */
    }
    throw new Error(message)
  }
  if (res.status === 204) return undefined as T
  return res.json()
}

export const api = {
  setup: () => fetch('/api/setup').then((r) => json<SetupStatus>(r)),
  setIpmitool: (ipmitoolPath: string) =>
    fetch('/api/setup/ipmitool', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ipmitoolPath }),
    }).then((r) => json<SetupStatus>(r)),
  fleet: (sort?: string) =>
    fetch(`/api/servers${sort ? `?sort=${encodeURIComponent(sort)}` : ''}`).then((r) =>
      json<FleetServer[]>(r),
    ),
  server: (id: string) => fetch(`/api/servers/${id}`).then((r) => json<ServerDetail>(r)),
  history: (id: string) =>
    fetch(`/api/servers/${id}/history`).then((r) =>
      json<{ points: HistoryPoint[]; profileChanges: AuditDto[] }>(r),
    ),
  addServer: (body: {
    name: string
    bmcHost: string
    username: string
    password: string
    transport?: number
  }) =>
    fetch('/api/servers', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    }).then((r) => json<ServerDetail>(r)),
  updateLimits: (
    id: string,
    body: Partial<{
      inletWarnC: number
      inletCritC: number
      cpuWarnC: number
      cpuCritC: number
      staleAfterSeconds: number
      verificationWindowSeconds: number
      limitsVerified: boolean
      sensorMappingsVerified: boolean
    }>,
  ) =>
    fetch(`/api/servers/${id}/limits`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    }).then((r) => json<ServerDetail>(r)),
  applyProfile: (id: string, profileId: string) =>
    fetch(`/api/servers/${id}/profiles`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ profileId }),
    }).then((r) => json<AuditDto>(r)),
  deleteServer: (id: string) => fetch(`/api/servers/${id}`, { method: 'DELETE' }).then((r) => json(r)),
}

export function connectionLabel(state: ConnectionState): string {
  const map = ['Unknown', 'Connected', 'Disconnected', 'Stale', 'Error']
  return typeof state === 'number' ? map[state] ?? String(state) : state
}

export function writeLabel(cap: WriteCapability): string {
  if (cap === 1 || cap === 'VerifiedWrite') return 'Verified write'
  return 'Read-only'
}

export function auditStatusLabel(status: number): string {
  const map = [
    'Pending',
    'Applying',
    'Verifying',
    'Succeeded',
    'Rolled back',
    'Rollback unconfirmed',
    'Failed',
    'Refused',
    'Interrupted',
  ]
  return map[status] ?? String(status)
}
