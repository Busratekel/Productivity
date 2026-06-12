const DEV_ORIGIN = 'http://localhost:7001';

function resolveOrigin(): string {
  const fromEnv = import.meta.env.VITE_API_ORIGIN;
  if (typeof fromEnv === 'string' && fromEnv.length > 0) {
    return fromEnv.replace(/\/$/, '');
  }
  if (import.meta.env.DEV) {
    return DEV_ORIGIN;
  }
  return '';
}

export const API_ORIGIN = resolveOrigin();
export const API_BASE_URL = API_ORIGIN ? `${API_ORIGIN}/api` : '/api';

/** @param path e.g. '/shifts' or '/api/shifts' */
export function apiUrl(path: string): string {
  const normalized = path.startsWith('/') ? path : `/${path}`;
  const apiPath = normalized.startsWith('/api') ? normalized : `/api${normalized}`;
  return API_ORIGIN ? `${API_ORIGIN}${apiPath}` : apiPath;
}
