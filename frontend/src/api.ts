export type Role = 'Admin' | 'Importer' | 'Reader';
export type Page<T> = { items: T[]; total: number; page: number; pageSize: number };
export type ImportJob = {
  jobId: string; originalFileName: string; contentSha256: string; status: number | string;
  processedRecords: number; successCount: number; errorCount: number; duplicateCount: number;
  lastProcessedRecord: number; totalRecords: number | null; retryable: boolean; attemptCount: number;
  failureCode: string | null; failureReason: string | null; cancelRequested: boolean;
  createdAt: string; startedAt: string | null; completedAt: string | null; fileDeletedAt: string | null;
};
export type ImportError = {
  id: number; recordNumber: number | null; lineNumber: number | null; errorCode: string;
  fieldName: string | null; errorMessage: string; customerId: string | null; nationalId: string | null;
};
export type Report = {
  jobCount: number; pending: number; processing: number; completed: number; failed: number;
  partiallyCompleted: number; successCount: number; errorCount: number; duplicateCount: number;
};
export type Customer = {
  id: number; customerId: string; firstName: string; lastName: string; nationalId: string;
  email: string; phone: string; birthDate: string; createdDate: string; importJobId: string;
};

const TOKEN_KEY = 'yui-import-token';
export const getToken = () => sessionStorage.getItem(TOKEN_KEY);
export const saveToken = (token: string) => sessionStorage.setItem(TOKEN_KEY, token);
export const clearToken = () => sessionStorage.removeItem(TOKEN_KEY);

export function roleFromToken(token: string): Role | null {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')));
    const role = payload['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'] ?? payload.role;
    return role === 'Admin' || role === 'Importer' || role === 'Reader' ? role : null;
  } catch { return null; }
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const token = getToken();
  const headers = new Headers(init.headers);
  if (token) headers.set('Authorization', `Bearer ${token}`);
  if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const response = await fetch(path, { ...init, headers });
  if (!response.ok) {
    let message = `${response.status} ${response.statusText}`;
    try {
      const problem = await response.json();
      message = problem.detail || problem.title || problem.message || message;
    } catch { /* keep HTTP status */ }
    if (response.status === 401) { clearToken(); window.dispatchEvent(new Event('yui:unauthorized')); }
    throw new Error(message);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export const api = {
  login: (username: string, password: string) => request<{ accessToken: string; tokenType: string; expiresInSeconds: number }>('/api/auth/token', {
    method: 'POST', body: JSON.stringify({ username, password }),
  }),
  jobs: (page = 1) => request<Page<ImportJob>>(`/api/imports?page=${page}&pageSize=20`),
  report: () => request<Report>('/api/reports/summary'),
  upload: (file: File) => {
    const body = new FormData(); body.append('file', file);
    return request<{ jobId: string; status: number; existing: boolean }>('/api/imports', {
      method: 'POST', headers: { 'Idempotency-Key': crypto.randomUUID() }, body,
    });
  },
  progress: (id: string) => request<Pick<ImportJob, 'jobId' | 'status' | 'processedRecords' | 'successCount' | 'errorCount' | 'duplicateCount' | 'totalRecords'>>(`/api/imports/${id}/progress`),
  errors: (id: string, page: number, errorCode: string, fieldName: string) => {
    const query = new URLSearchParams({ page: String(page), pageSize: '20' });
    if (errorCode) query.set('errorCode', errorCode);
    if (fieldName) query.set('fieldName', fieldName);
    return request<Page<ImportError>>(`/api/imports/${id}/errors?${query}`);
  },
  retry: (id: string) => request<unknown>(`/api/imports/${id}/retry`, { method: 'POST' }),
  cancel: (id: string) => request<unknown>(`/api/imports/${id}/cancel`, { method: 'POST' }),
  customers: (page: number, customerId: string, nationalId: string) => {
    const query = new URLSearchParams({ page: String(page), pageSize: '20' });
    if (customerId) query.set('customerId', customerId);
    if (nationalId) query.set('nationalId', nationalId);
    return request<Page<Customer>>(`/api/customers?${query}`);
  },
  exportErrors: async (id: string, errorCode: string, fieldName: string) => {
    const query = new URLSearchParams();
    if (errorCode) query.set('errorCode', errorCode);
    if (fieldName) query.set('fieldName', fieldName);
    const token = getToken();
    const response = await fetch(`/api/imports/${id}/errors/export?${query}`, { headers: { Authorization: `Bearer ${token}` } });
    if (!response.ok) throw new Error(`Export failed (${response.status})`);
    return response.blob();
  },
};
