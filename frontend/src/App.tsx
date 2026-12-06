import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent, ReactNode } from 'react';
import {
  Activity, AlertCircle, ArrowDownToLine, ArrowLeft, ArrowRight, CheckCircle2,
  Database, FileSpreadsheet, FileUp, Filter, LayoutDashboard, LoaderCircle, LogOut,
  RefreshCw, Search, ShieldCheck, Users, X, XCircle,
} from 'lucide-react';
import { api, clearToken, getToken, ImportError, ImportJob, Page, Report, roleFromToken, Role, Customer, saveToken } from './api';

type Tab = 'overview' | 'imports' | 'customers';
const STATUS: Record<string, string> = { '0': 'Pending', '1': 'Processing', '2': 'Completed', '3': 'Failed', '4': 'Partially completed', Pending: 'Pending', Processing: 'Processing', Completed: 'Completed', Failed: 'Failed', PartiallyCompleted: 'Partially completed' };
const statusName = (value: number | string) => STATUS[String(value)] ?? String(value);
const active = (job: ImportJob) => ['Pending', 'Processing'].includes(statusName(job.status));
const fmt = (value: number) => new Intl.NumberFormat('en-US').format(value ?? 0);
const date = (value: string | null) => value ? new Date(value).toLocaleString() : '—';

export default function App() {
  const [token, setToken] = useState<string | null>(getToken());
  const [role, setRole] = useState<Role | null>(() => getToken() ? roleFromToken(getToken()!) : null);
  const [tab, setTab] = useState<Tab>('overview');
  const [jobs, setJobs] = useState<ImportJob[]>([]);
  const [report, setReport] = useState<Report | null>(null);
  const [loading, setLoading] = useState(false);
  const [notice, setNotice] = useState<{ kind: 'error' | 'success'; text: string } | null>(null);
  const [selected, setSelected] = useState<ImportJob | null>(null);
  const [uploading, setUploading] = useState(false);

  const signOut = useCallback(() => { clearToken(); setToken(null); setRole(null); setJobs([]); setReport(null); setSelected(null); }, []);
  useEffect(() => { const handler = () => signOut(); window.addEventListener('yui:unauthorized', handler); return () => window.removeEventListener('yui:unauthorized', handler); }, [signOut]);

  const refresh = useCallback(async (quiet = false) => {
    if (!token || !role) return;
    if (!quiet) setLoading(true);
    try {
      if (role !== 'Reader') {
        const result = await api.jobs(); setJobs(result.items);
      }
      if (role === 'Admin' || role === 'Reader') setReport(await api.report());
      setNotice(null);
    } catch (error) { setNotice({ kind: 'error', text: error instanceof Error ? error.message : 'Could not load data.' }); }
    finally { if (!quiet) setLoading(false); }
  }, [token, role]);

  useEffect(() => { if (token && role) void refresh(); }, [token, role, refresh]);
  useEffect(() => {
    if (!token || role === 'Reader' || !jobs.some(active)) return;
    const timer = window.setInterval(() => { void refresh(true); }, 3000);
    return () => window.clearInterval(timer);
  }, [token, role, jobs, refresh]);

  const onLogin = (accessToken: string) => {
    const nextRole = roleFromToken(accessToken);
    if (!nextRole) { setNotice({ kind: 'error', text: 'The API returned a token with an unsupported role.' }); return; }
    saveToken(accessToken); setToken(accessToken); setRole(nextRole); setTab('overview'); setNotice(null);
  };
  const onUpload = async (file: File) => {
    setUploading(true);
    try { const result = await api.upload(file); setNotice({ kind: 'success', text: `${file.name} accepted. Job ID: ${result.jobId}${result.existing ? ' (existing job)' : ''}` }); setTab('imports'); await refresh(true); }
    catch (error) { setNotice({ kind: 'error', text: error instanceof Error ? error.message : 'Upload failed.' }); }
    finally { setUploading(false); }
  };
  const onAction = async (action: 'retry' | 'cancel', job: ImportJob) => {
    try { await api[action](job.jobId); setNotice({ kind: 'success', text: action === 'retry' ? 'Retry request accepted.' : 'Cancellation requested.' }); setSelected(null); await refresh(true); }
    catch (error) { setNotice({ kind: 'error', text: error instanceof Error ? error.message : `${action} failed.` }); }
  };

  if (!token || !role) return <Login onLogin={onLogin} notice={notice} />;
  const canManage = role === 'Admin' || role === 'Importer';
  return <div className="app-shell">
    <aside className="sidebar">
      <div className="brand"><div className="brand-mark"><FileSpreadsheet size={21}/></div><div><strong>YUI Import</strong><span>DATA OPERATIONS</span></div></div>
      <div className="workspace-label">WORKSPACE</div>
      <nav>
        <button className={tab === 'overview' ? 'nav-item active' : 'nav-item'} onClick={() => setTab('overview')}><LayoutDashboard size={18}/> Overview</button>
        {canManage && <button className={tab === 'imports' ? 'nav-item active' : 'nav-item'} onClick={() => setTab('imports')}><Activity size={18}/> Import jobs</button>}
        {(role === 'Admin' || role === 'Reader') && <button className={tab === 'customers' ? 'nav-item active' : 'nav-item'} onClick={() => setTab('customers')}><Users size={18}/> Customers</button>}
      </nav>
      <div className="sidebar-bottom"><div className="secure-note"><ShieldCheck size={17}/><div><b>Secure workspace</b><span>Authenticated session</span></div></div><button className="logout" onClick={signOut}><LogOut size={17}/> Sign out</button></div>
    </aside>
    <main className="main-area">
      <header className="topbar"><div><div className="eyebrow">YUI / OPERATIONS</div><h1>{tab === 'overview' ? 'Overview' : tab === 'imports' ? 'Import jobs' : 'Customer records'}</h1></div><div className="top-actions"><span className="role-pill"><span className="online-dot"/>{role}</span><button className="icon-button" title="Refresh data" onClick={() => void refresh()} disabled={loading}><RefreshCw size={17} className={loading ? 'spin' : ''}/></button><div className="avatar">{role.slice(0, 1)}</div></div></header>
      <div className="content">
        {notice && <div className={`notice ${notice.kind}`}><span>{notice.kind === 'error' ? <AlertCircle size={17}/> : <CheckCircle2 size={17}/>}</span>{notice.text}<button onClick={() => setNotice(null)}><X size={16}/></button></div>}
        {tab === 'overview' && <Overview role={role} jobs={jobs} report={report} onUpload={onUpload} uploading={uploading} onSelect={setSelected} onGoImports={() => setTab('imports')}/>}
        {tab === 'imports' && canManage && <Imports jobs={jobs} onSelect={setSelected} onUpload={onUpload} uploading={uploading}/>}
        {tab === 'customers' && (role === 'Admin' || role === 'Reader') && <Customers />}
      </div>
      {selected && <JobDrawer job={selected} onClose={() => setSelected(null)} onAction={onAction} />}
    </main>
  </div>;
}

function Login({ onLogin, notice }: { onLogin: (token: string) => void; notice: { kind: 'error' | 'success'; text: string } | null }) {
  const [username, setUsername] = useState(''); const [password, setPassword] = useState(''); const [busy, setBusy] = useState(false); const [error, setError] = useState('');
  const submit = async (event: FormEvent) => { event.preventDefault(); setBusy(true); setError(''); try { const result = await api.login(username, password); onLogin(result.accessToken); } catch (e) { setError(e instanceof Error ? e.message : 'Sign in failed.'); } finally { setBusy(false); } };
  return <div className="login-page"><div className="login-art"><div className="art-grid"/><div className="art-content"><div className="brand light"><div className="brand-mark"><FileSpreadsheet size={21}/></div><div><strong>YUI Import</strong><span>DATA OPERATIONS</span></div></div><div className="art-copy"><div className="eyebrow">HIGH-VOLUME DATA PIPELINE</div><h1>Move data.<br/><em>Not bottlenecks.</em></h1><p>A clear view of every import, every record, and every outcome.</p></div><div className="art-footer"><span><Activity size={15}/> Streaming ingestion</span><span><Database size={15}/> PostgreSQL powered</span><span><ShieldCheck size={15}/> Role-based access</span></div></div></div><div className="login-panel"><form className="login-card" onSubmit={submit}><div className="login-kicker">WELCOME BACK</div><h2>Sign in to YUI</h2><p>Use the account configured for your API environment.</p>{(error || notice?.kind === 'error') && <div className="form-error"><AlertCircle size={16}/>{error || notice?.text}</div>}<label>Username<input value={username} onChange={e => setUsername(e.target.value)} autoComplete="username" placeholder="Your username" required/></label><label>Password<input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" placeholder="Your password" required/></label><button className="primary full" disabled={busy}>{busy ? <LoaderCircle className="spin" size={17}/> : null} Sign in <ArrowRight size={17}/></button><div className="login-foot"><ShieldCheck size={15}/> Protected with short-lived JWT sessions</div></form><div className="panel-copyright">YUI IMPORT · OPERATIONS CONSOLE</div></div></div>;
}

function Overview({ role, jobs, report, onUpload, uploading, onSelect, onGoImports }: { role: Role; jobs: ImportJob[]; report: Report | null; onUpload: (f: File) => void; uploading: boolean; onSelect: (j: ImportJob) => void; onGoImports: () => void }) {
  const recent = jobs.slice(0, 5);
  return <>
    <div className="welcome-row"><div><div className="eyebrow">LIVE SYSTEM SNAPSHOT</div><h2>Your import activity, at a glance.</h2><p>Monitor processing, inspect record outcomes, and keep your data flowing.</p></div>{(role === 'Admin' || role === 'Importer') && <UploadButton onUpload={onUpload} uploading={uploading}/>}</div>
    {report && <div className="stats-grid"><Stat icon={<FileSpreadsheet/>} label="TOTAL JOBS" value={report.jobCount} tone="blue"/><Stat icon={<CheckCircle2/>} label="SUCCESSFUL ROWS" value={report.successCount} tone="green"/><Stat icon={<AlertCircle/>} label="VALIDATION ERRORS" value={report.errorCount} tone="orange"/><Stat icon={<Database/>} label="DUPLICATE ROWS" value={report.duplicateCount} tone="purple"/></div>}
    {report && <div className="status-strip card"><div className="section-heading"><div><h3>Job status distribution</h3><p>Current status across all visible imports</p></div><span className="muted-tag">ALL TIME</span></div><div className="status-bars">{[['Completed', report.completed, 'green'], ['Processing', report.processing, 'blue'], ['Pending', report.pending, 'amber'], ['Partial', report.partiallyCompleted, 'purple'], ['Failed', report.failed, 'red']].map(([label, count, color]) => <div className="status-bar-row" key={String(label)}><span>{label}</span><div className="bar-track"><div className={`bar-fill ${color}`} style={{ width: `${report.jobCount ? Math.max(Number(count) / report.jobCount * 100, Number(count) ? 2 : 0) : 0}%` }}/></div><b>{fmt(Number(count))}</b></div>)}</div></div>}
    {role !== 'Reader' && <div className="card recent-card"><div className="section-heading"><div><h3>Recent imports</h3><p>The latest jobs in your workspace</p></div><button className="text-button" onClick={onGoImports}>View all <ArrowRight size={15}/></button></div><JobTable jobs={recent} onSelect={onSelect} compact/></div>}
    {role === 'Reader' && <div className="card reader-card"><div className="reader-icon"><Users size={23}/></div><div><h3>Read-only access</h3><p>You can review customer records and aggregate import reports. Import job management is available to Admin and Importer roles.</p></div></div>}
  </>;
}
function Stat({ icon, label, value, tone }: { icon: ReactNode; label: string; value: number; tone: string }) { return <div className="stat-card"><div className={`stat-icon ${tone}`}>{icon}</div><div><span>{label}</span><strong>{fmt(value)}</strong></div><div className="stat-corner">↗</div></div>; }

function UploadButton({ onUpload, uploading }: { onUpload: (f: File) => void; uploading: boolean }) {
  const [drag, setDrag] = useState(false);
  return <label className={`upload-cta ${drag ? 'dragging' : ''} ${uploading ? 'disabled' : ''}`} onDragOver={e => { e.preventDefault(); setDrag(true); }} onDragLeave={() => setDrag(false)} onDrop={e => { e.preventDefault(); setDrag(false); const file = e.dataTransfer.files[0]; if (file && file.name.toLowerCase().endsWith('.csv')) onUpload(file); }}>
    <input type="file" accept=".csv,text/csv" disabled={uploading} onChange={e => { const file = e.target.files?.[0]; if (file) onUpload(file); e.currentTarget.value = ''; }}/>
    {uploading ? <LoaderCircle className="spin" size={19}/> : <FileUp size={19}/>}<span>{uploading ? 'Uploading…' : 'Upload CSV'}</span>
  </label>;
}

function Imports({ jobs, onSelect, onUpload, uploading }: { jobs: ImportJob[]; onSelect: (j: ImportJob) => void; onUpload: (f: File) => void; uploading: boolean }) {
  const [filter, setFilter] = useState('All'); const [search, setSearch] = useState('');
  const filtered = useMemo(() => jobs.filter(j => (filter === 'All' || statusName(j.status) === filter) && j.originalFileName.toLowerCase().includes(search.toLowerCase())), [jobs, filter, search]);
  return <><div className="page-intro"><div><h2>Import history</h2><p>Track every uploaded file and inspect its processing results.</p></div><UploadButton onUpload={onUpload} uploading={uploading}/></div><div className="card table-card"><div className="table-toolbar"><div className="search-box"><Search size={16}/><input value={search} onChange={e => setSearch(e.target.value)} placeholder="Search file name…"/></div><div className="filter-select"><Filter size={15}/><select value={filter} onChange={e => setFilter(e.target.value)}><option>All</option><option>Pending</option><option>Processing</option><option>Completed</option><option>Partially completed</option><option>Failed</option></select></div><span className="result-count">{filtered.length} jobs</span></div><JobTable jobs={filtered} onSelect={onSelect}/></div></>;
}

function JobTable({ jobs, onSelect, compact = false }: { jobs: ImportJob[]; onSelect: (j: ImportJob) => void; compact?: boolean }) {
  if (!jobs.length) return <div className="empty-state"><div className="empty-icon"><FileSpreadsheet size={24}/></div><b>No imports yet</b><span>Upload a CSV file to create your first import job.</span></div>;
  return <div className="table-wrap"><table><thead><tr><th>FILE / JOB</th><th>STATUS</th><th>PROCESSED</th><th>SUCCESS</th><th>ERRORS</th><th>DUPLICATES</th><th>CREATED</th><th/></tr></thead><tbody>{jobs.map(job => <tr key={job.jobId} onClick={() => onSelect(job)} className="clickable-row"><td><div className="file-cell"><div className="file-icon"><FileSpreadsheet size={17}/></div><div><b>{job.originalFileName}</b><span>{job.jobId.slice(0, 8)}…</span></div></div></td><td><Status value={job.status}/></td><td><b className="numeric">{fmt(job.processedRecords)}</b>{job.totalRecords !== null && <span className="sub-cell"> / {fmt(job.totalRecords)}</span>}</td><td className="positive numeric">{fmt(job.successCount)}</td><td className="negative numeric">{fmt(job.errorCount)}</td><td className="numeric">{fmt(job.duplicateCount)}</td><td className="date-cell">{date(job.createdAt)}</td><td><button className="row-arrow" aria-label="View job"><ArrowRight size={16}/></button></td></tr>)}</tbody></table>{compact && <div className="table-footnote">Showing the 5 most recent jobs</div>}</div>;
}
function Status({ value }: { value: number | string }) { const name = statusName(value); const cls = name === 'Completed' ? 'success' : name === 'Processing' ? 'processing' : name === 'Pending' ? 'pending' : name === 'Failed' ? 'failed' : 'partial'; return <span className={`status-badge ${cls}`}><i/>{name}</span>; }

function JobDrawer({ job, onClose, onAction }: { job: ImportJob; onClose: () => void; onAction: (a: 'retry' | 'cancel', j: ImportJob) => void }) {
  const [errors, setErrors] = useState<Page<ImportError> | null>(null); const [page, setPage] = useState(1); const [errorCode, setErrorCode] = useState(''); const [fieldName, setFieldName] = useState(''); const [busy, setBusy] = useState(false); const [current, setCurrent] = useState(job);
  const loadErrors = useCallback(async () => { try { setErrors(await api.errors(job.jobId, page, errorCode, fieldName)); } catch { setErrors(null); } }, [job.jobId, page, errorCode, fieldName]);
  useEffect(() => { void loadErrors(); }, [loadErrors]);
  useEffect(() => { if (!active(current)) return; const timer = window.setInterval(async () => { try { const progress = await api.progress(job.jobId); setCurrent(previous => ({ ...previous, ...progress })); } catch { /* drawer can remain open if the request is transiently unavailable */ } }, 2500); return () => window.clearInterval(timer); }, [current, job.jobId]);
  const exportCsv = async () => { setBusy(true); try { const blob = await api.exportErrors(job.jobId, errorCode, fieldName); const url = URL.createObjectURL(blob); const a = document.createElement('a'); a.href = url; a.download = `import-errors-${job.jobId}.csv`; a.click(); URL.revokeObjectURL(url); } catch (e) { alert(e instanceof Error ? e.message : 'Export failed'); } finally { setBusy(false); } };
  const canCancel = ['Pending', 'Processing'].includes(statusName(current.status));
  return <div className="drawer-backdrop" onMouseDown={e => { if (e.target === e.currentTarget) onClose(); }}><aside className="drawer"><div className="drawer-head"><div><div className="eyebrow">IMPORT DETAILS</div><h2>Job overview</h2></div><button className="icon-button" onClick={onClose}><X size={18}/></button></div><div className="drawer-file"><div className="file-icon large"><FileSpreadsheet size={22}/></div><div><b>{current.originalFileName}</b><span>{current.jobId}</span></div></div><div className="drawer-status"><Status value={current.status}/><span>Created {date(current.createdAt)}</span></div><div className="progress-block"><div className="progress-title"><b>Processing progress</b><strong>{current.totalRecords ? `${Math.min(100, Math.round(current.processedRecords / current.totalRecords * 100))}%` : fmt(current.processedRecords)}</strong></div><div className="progress-track"><div style={{ width: `${current.totalRecords ? Math.min(100, current.processedRecords / current.totalRecords * 100) : active(current) ? 12 : 100}%` }}/></div><span>{fmt(current.processedRecords)} of {current.totalRecords === null ? '—' : fmt(current.totalRecords)} records processed</span></div><div className="drawer-metrics"><Metric label="Successful" value={current.successCount} tone="green"/><Metric label="Errors" value={current.errorCount} tone="red"/><Metric label="Duplicates" value={current.duplicateCount} tone="purple"/></div>{current.failureReason && <div className="failure-note"><AlertCircle size={16}/><div><b>{current.failureCode || 'Import failed'}</b><span>{current.failureReason}</span></div></div>}<div className="drawer-actions">{current.retryable && statusName(current.status) === 'Failed' && <button className="secondary" onClick={() => onAction('retry', current)}><RefreshCw size={16}/> Retry job</button>}{canCancel && <button className="danger-outline" onClick={() => onAction('cancel', current)}><XCircle size={16}/> Cancel job</button>}</div><div className="errors-section"><div className="section-heading"><div><h3>Record issues</h3><p>Validation errors and duplicate rows</p></div><button className="icon-button" title="Export CSV" onClick={() => void exportCsv()} disabled={busy}><ArrowDownToLine size={17}/></button></div><div className="error-filters"><input placeholder="Error code" value={errorCode} onChange={e => { setPage(1); setErrorCode(e.target.value); }}/><input placeholder="Field name" value={fieldName} onChange={e => { setPage(1); setFieldName(e.target.value); }}/></div>{errors?.items.length ? <div className="error-list">{errors.items.map(item => <div className="error-item" key={item.id}><div><b>{item.errorCode}</b><span>{item.fieldName || 'General'} · line {item.lineNumber ?? '—'}</span></div><p>{item.errorMessage}</p>{item.customerId && <small>Customer ID: {item.customerId}</small>}</div>)}</div> : <div className="empty-small">No matching issues found.</div>}{errors && errors.total > 20 && <div className="pager"><span>{fmt(errors.total)} records</span><button disabled={page <= 1} onClick={() => setPage(p => p - 1)}><ArrowLeft size={15}/></button><span>Page {page}</span><button disabled={page * 20 >= errors.total} onClick={() => setPage(p => p + 1)}><ArrowRight size={15}/></button></div>}</div></aside></div>;
}
function Metric({ label, value, tone }: { label: string; value: number; tone: string }) { return <div className="drawer-metric"><span>{label}</span><b className={tone}>{fmt(value)}</b></div>; }

function Customers() {
  const [page, setPage] = useState(1); const [customerId, setCustomerId] = useState(''); const [nationalId, setNationalId] = useState(''); const [result, setResult] = useState<Page<Customer> | null>(null); const [busy, setBusy] = useState(false); const [error, setError] = useState('');
  const search = async (nextPage = 1) => { setBusy(true); setError(''); try { setResult(await api.customers(nextPage, customerId, nationalId)); setPage(nextPage); } catch (e) { setError(e instanceof Error ? e.message : 'Could not load customers.'); } finally { setBusy(false); } };
  useEffect(() => { void search(1); }, []);
  return <><div className="page-intro"><div><h2>Customer directory</h2><p>Search successfully imported customer records.</p></div></div><div className="card table-card"><div className="customer-filters"><label>Customer ID<input value={customerId} onChange={e => setCustomerId(e.target.value)} placeholder="e.g. CUST-0001"/></label><label>National ID<input value={nationalId} onChange={e => setNationalId(e.target.value)} placeholder="National ID"/></label><button className="primary" onClick={() => void search(1)} disabled={busy}><Search size={16}/> Search</button></div>{error && <div className="notice error">{error}</div>}{busy ? <div className="loading-state"><LoaderCircle className="spin"/> Loading customers…</div> : result?.items.length ? <><div className="table-wrap"><table><thead><tr><th>CUSTOMER</th><th>NATIONAL ID</th><th>EMAIL</th><th>PHONE</th><th>BIRTH DATE</th><th>IMPORTED</th></tr></thead><tbody>{result.items.map(c => <tr key={c.id}><td><div className="customer-name"><b>{c.firstName} {c.lastName}</b><span>{c.customerId}</span></div></td><td className="numeric">{c.nationalId}</td><td>{c.email}</td><td>{c.phone}</td><td>{c.birthDate}</td><td className="date-cell">{date(c.createdDate)}</td></tr>)}</tbody></table></div><div className="pager table-pager"><span>{fmt(result.total)} customers</span><button disabled={page <= 1} onClick={() => void search(page - 1)}><ArrowLeft size={15}/></button><span>Page {page}</span><button disabled={page * result.pageSize >= result.total} onClick={() => void search(page + 1)}><ArrowRight size={15}/></button></div></> : <div className="empty-state"><div className="empty-icon"><Users size={24}/></div><b>No customer records found</b><span>Try a different search or wait for an import to complete.</span></div>}</div></>;
}
