import { Link, Navigate, Route, Routes, useParams } from 'react-router-dom'
import { useCallback, useEffect, useMemo, useState } from 'react'
import {
  Area,
  CartesianGrid,
  ComposedChart,
  Legend,
  Line,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import {
  api,
  auditStatusLabel,
  connectionLabel,
  type AuditDto,
  type FleetServer,
  type HistoryPoint,
  type ServerDetail,
  type SetupStatus,
  writeLabel,
} from './api'
import './App.css'

export default function App() {
  return (
    <div className="app-shell">
      <header className="topbar">
        <Link to="/" className="brand">
          IPMI Fan Control
        </Link>
        <nav>
          <Link to="/">Fleet</Link>
          <Link to="/setup">Setup</Link>
          <Link to="/add">Add server</Link>
        </nav>
      </header>
      <main>
        <Routes>
          <Route path="/" element={<FleetPage />} />
          <Route path="/setup" element={<SetupPage />} />
          <Route path="/add" element={<AddServerPage />} />
          <Route path="/servers/:id" element={<ServerPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </main>
    </div>
  )
}

function FleetPage() {
  const [servers, setServers] = useState<FleetServer[]>([])
  const [sort, setSort] = useState('rpm')
  const [error, setError] = useState<string>()

  const load = useCallback(() => {
    api
      .fleet(sort)
      .then(setServers)
      .catch((e) => setError(String(e.message ?? e)))
  }, [sort])

  useEffect(() => {
    load()
    const t = setInterval(load, 5000)
    return () => clearInterval(t)
  }, [load])

  return (
    <section>
      <div className="page-head">
        <div>
          <h1>Fleet</h1>
          <p>Which Dell hosts are spinning up, why, and which verified cooling profiles you can apply.</p>
        </div>
        <label className="sort">
          Sort
          <select value={sort} onChange={(e) => setSort(e.target.value)}>
            <option value="rpm">Fan speed (RPM)</option>
            <option value="temp">Temperature</option>
            <option value="increase">Fan speed + temp</option>
            <option value="name">Name</option>
          </select>
        </label>
      </div>
      {error && <div className="banner error">{error}</div>}
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Name</th>
              <th>Model</th>
              <th>State</th>
              <th>Profile</th>
              <th>Hottest</th>
              <th>Inlet</th>
              <th>Fan speed</th>
              <th>Warnings</th>
            </tr>
          </thead>
          <tbody>
            {servers.map((s) => (
              <tr key={s.id}>
                <td>
                  <Link to={`/servers/${s.id}`}>{s.name}</Link>
                </td>
                <td>{s.model ?? '—'}</td>
                <td>
                  <span className={`pill state-${connectionLabel(s.connectionState).toLowerCase()}`}>
                    {connectionLabel(s.connectionState)}
                  </span>
                </td>
                <td>{s.activeProfileLabel ?? '—'}</td>
                <td>
                  {s.hottestSensorC != null
                    ? `${s.hottestSensorLabel} ${s.hottestSensorC.toFixed(1)}°C`
                    : '—'}
                </td>
                <td>{s.inletC != null ? `${s.inletC.toFixed(1)}°C` : '—'}</td>
                <td>{s.highestFanRpm != null ? `${s.highestFanRpm} RPM` : '—'}</td>
                <td>
                  <div className="warn-list">
                    {s.warnings
                      .filter((w) => w.severity !== 'info')
                      .map((w) => (
                        <span key={w.code + w.message} className={`warn ${w.severity}`}>
                          {w.message}
                        </span>
                      ))}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

function SetupPage() {
  const [status, setStatus] = useState<SetupStatus>()
  const [path, setPath] = useState('')
  const [message, setMessage] = useState<string>()

  useEffect(() => {
    api.setup().then((s) => {
      setStatus(s)
      setPath(s.ipmitoolPath ?? '')
    })
  }, [])

  async function save() {
    const s = await api.setIpmitool(path)
    setStatus(s)
    setMessage(s.ipmitoolFound ? `Found ${s.ipmitoolVersion}` : 'ipmitool not found at that path')
  }

  if (!status) return <p>Loading setup…</p>

  return (
    <section className="panel">
      <h1>Setup</h1>
      <p>
        Binds to <code>{status.bindAddress}:{status.port}</code>. Database:{' '}
        <code>{status.databasePath}</code>. Default transport: <code>{status.defaultTransport}</code>.
      </p>
      <div className={`banner ${status.ipmitoolFound ? 'ok' : 'warn'}`}>
        {status.ipmitoolFound
          ? `ipmitool OK — ${status.ipmitoolPath} (${status.ipmitoolVersion})`
          : 'ipmitool.exe not found yet. Simulator mode works without it. For real Dell BMCs, point to a Windows ipmitool build.'}
      </div>
      <label>
        ipmitool path
        <input value={path} onChange={(e) => setPath(e.target.value)} placeholder="C:\tools\ipmitool\ipmitool.exe" />
      </label>
      <button type="button" onClick={save}>
        Verify executable
      </button>
      {message && <p>{message}</p>}
      <p className="muted">
        BMC passwords are stored with Windows DPAPI under the account running this app. They never appear in API
        responses or logs.
      </p>
    </section>
  )
}

function AddServerPage() {
  const [name, setName] = useState('')
  const [host, setHost] = useState('')
  const [user, setUser] = useState('')
  const [pass, setPass] = useState('')
  const [transport, setTransport] = useState(0)
  const [error, setError] = useState<string>()
  const [createdId, setCreatedId] = useState<string>()

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setError(undefined)
    try {
      const server = await api.addServer({
        name,
        bmcHost: host,
        username: user,
        password: pass,
        transport,
      })
      setCreatedId(server.id)
    } catch (err) {
      setError(String((err as Error).message ?? err))
    }
  }

  if (createdId) return <Navigate to={`/servers/${createdId}`} replace />

  return (
    <section className="panel">
      <h1>Add server</h1>
      <form className="form" onSubmit={submit}>
        <label>
          Name
          <input required value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <label>
          BMC hostname / IP
          <input required value={host} onChange={(e) => setHost(e.target.value)} />
        </label>
        <label>
          Username
          <input required value={user} onChange={(e) => setUser(e.target.value)} autoComplete="username" />
        </label>
        <label>
          Password
          <input
            required
            type="password"
            value={pass}
            onChange={(e) => setPass(e.target.value)}
            autoComplete="current-password"
          />
        </label>
        <label>
          Transport
          <select value={transport} onChange={(e) => setTransport(Number(e.target.value))}>
            <option value={0}>Simulator</option>
            <option value={1}>ipmitool (read) + Dell Redfish profiles</option>
          </select>
        </label>
        {error && <div className="banner error">{error}</div>}
        <button type="submit">Discover</button>
      </form>
    </section>
  )
}

function ServerPage() {
  const { id = '' } = useParams()
  const [server, setServer] = useState<ServerDetail>()
  const [points, setPoints] = useState<HistoryPoint[]>([])
  const [audits, setAudits] = useState<AuditDto[]>([])
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => {
    if (!id) return
    Promise.all([api.server(id), api.history(id)])
      .then(([s, h]) => {
        setServer(s)
        setPoints(h.points)
        setAudits(h.profileChanges)
      })
      .catch((e) => setError(String(e.message ?? e)))
  }, [id])

  useEffect(() => {
    load()
    const t = setInterval(load, 5000)
    return () => clearInterval(t)
  }, [load])

  const chartData = useMemo(() => {
    const byTime = new Map<string, Record<string, number | string>>()
    for (const p of points) {
      if (p.value == null) continue
      const key = new Date(p.observedUtc).toISOString()
      const row = byTime.get(key) ?? { t: key }
      if (p.kind === 4) row.rpm = p.value
      else row.temp = Math.max(Number(row.temp ?? 0), p.value)
      byTime.set(key, row)
    }
    return [...byTime.values()].sort((a, b) => String(a.t).localeCompare(String(b.t)))
  }, [points])

  async function applyProfile(profileId: string) {
    if (!server) return
    setBusy(true)
    setError(undefined)
    try {
      await api.applyProfile(server.id, profileId)
      load()
    } catch (e) {
      setError(String((e as Error).message ?? e))
    } finally {
      setBusy(false)
    }
  }

  async function verifyLimits() {
    if (!server) return
    await api.updateLimits(server.id, {
      limitsVerified: true,
      sensorMappingsVerified: true,
      inletWarnC: server.inletWarnC,
      inletCritC: server.inletCritC,
      cpuWarnC: server.cpuWarnC,
      cpuCritC: server.cpuCritC,
      staleAfterSeconds: server.staleAfterSeconds,
      verificationWindowSeconds: server.verificationWindowSeconds,
    })
    load()
  }

  if (!server) return <p>Loading server…</p>

  const canWrite = server.writeCapability === 1 || server.writeCapability === 'VerifiedWrite'

  return (
    <section>
      <div className="page-head">
        <div>
          <h1>{server.name}</h1>
          <p>
            {server.vendor} {server.model} · {server.bmcType} · FW {server.firmwareVersion ?? '—'} ·{' '}
            {writeLabel(server.writeCapability)}
          </p>
        </div>
        <span className={`pill state-${connectionLabel(server.connectionState).toLowerCase()}`}>
          {connectionLabel(server.connectionState)}
        </span>
      </div>

      {server.warnings.some((w) => w.severity === 'error') && (
        <div className="banner error">
          {server.warnings
            .filter((w) => w.severity === 'error')
            .map((w) => w.message)
            .join(' · ')}
        </div>
      )}
      {error && <div className="banner error">{error}</div>}

      <div className="grid-2">
        <div className="panel">
          <h2>Sensors</h2>
          <table>
            <thead>
              <tr>
                <th>Name</th>
                <th>Value</th>
                <th>Health</th>
              </tr>
            </thead>
            <tbody>
              {server.sensors.map((s) => (
                <tr key={s.name}>
                  <td>{s.name}</td>
                  <td>
                    {s.value != null ? `${s.value} ${s.unit ?? ''}` : '—'}
                  </td>
                  <td>{['Unknown', 'Ok', 'Warning', 'Critical', 'Fault', 'Unavailable'][s.health]}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="panel">
          <h2>Cooling profiles</h2>
          <p className="muted">
            Active: <strong>{server.activeProfileLabel ?? '—'}</strong>. Labels map to Dell iDRAC{' '}
            <code>ThermalSettings.1.ThermalProfile</code> values only.
          </p>
          {!server.limitsVerified || !server.sensorMappingsVerified ? (
            <div className="banner warn">
              Limits/sensor mappings not verified yet.{' '}
              <button type="button" onClick={verifyLimits}>
                Mark verified (after checking BMC UI)
              </button>
            </div>
          ) : null}
          {!canWrite && (
            <div className="banner warn">
              Read-only until exact Dell model + firmware are on the verified allow-list. Vendor name alone never
              enables writes.
            </div>
          )}
          <div className="profile-actions">
            {server.availableProfiles.map((p) => (
              <button
                key={p.id}
                type="button"
                disabled={busy || !canWrite || !server.limitsVerified || !server.sensorMappingsVerified}
                onClick={() => applyProfile(p.id)}
                className={p.isRestoreOemAction ? 'oem' : ''}
              >
                {p.isRestoreOemAction ? 'Restore OEM automatic control' : p.label}
              </button>
            ))}
          </div>
          <h3>Capabilities</h3>
          <ul className="cap-list">
            {server.capabilities.map((c) => (
              <li key={c.name}>
                <strong>{c.name}</strong>: {c.supported ? 'yes' : 'no'} — {c.detail}
              </li>
            ))}
          </ul>
        </div>
      </div>

      <div className="panel chart-panel">
        <h2>Temperature & fan speed</h2>
        <div className="chart">
          <ResponsiveContainer width="100%" height={320}>
            <ComposedChart data={chartData}>
              <CartesianGrid strokeDasharray="3 3" stroke="#2a3544" />
              <XAxis dataKey="t" tickFormatter={(v) => new Date(v).toLocaleTimeString()} minTickGap={40} />
              <YAxis yAxisId="temp" unit="°C" stroke="#f0b429" />
              <YAxis yAxisId="rpm" orientation="right" unit=" RPM" stroke="#5bbcff" />
              <Tooltip labelFormatter={(v) => new Date(String(v)).toLocaleString()} />
              <Legend />
              <Area yAxisId="temp" type="monotone" dataKey="temp" name="Temp °C" stroke="#f0b429" fill="#f0b42933" />
              <Line yAxisId="rpm" type="monotone" dataKey="rpm" name="Fan speed RPM" stroke="#5bbcff" dot={false} />
              {audits
                .filter((a) => a.status === 3 || a.status === 4)
                .map((a) => (
                  <ReferenceLine
                    key={a.id}
                    yAxisId="temp"
                    x={a.startedUtc}
                    stroke="#ff7b72"
                    strokeDasharray="4 4"
                    label={{ value: a.requestedProfileLabel, fill: '#ff7b72', fontSize: 10 }}
                  />
                ))}
            </ComposedChart>
          </ResponsiveContainer>
        </div>
      </div>

      <div className="panel">
        <h2>Audit trail</h2>
        <table>
          <thead>
            <tr>
              <th>When</th>
              <th>Requested</th>
              <th>Verified</th>
              <th>Status</th>
              <th>Message</th>
            </tr>
          </thead>
          <tbody>
            {audits.map((a) => (
              <tr key={a.id}>
                <td>{new Date(a.startedUtc).toLocaleString()}</td>
                <td>{a.requestedProfileLabel}</td>
                <td>{a.verifiedProfileLabel ?? '—'}</td>
                <td>{auditStatusLabel(a.status)}</td>
                <td>{a.message}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}
