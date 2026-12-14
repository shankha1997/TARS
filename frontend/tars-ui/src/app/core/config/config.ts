/**
 * TARS API base URL. Override at runtime (before bootstrap) in index.html if needed:
 *   window.TARS_API_URL = 'https://tars-api.company.com';
 * The pre-rename names `window.ETHAN_API_URL` and `window.SUPPORT_AGENT_API_URL` still work.
 */
declare global {
  interface Window {
    TARS_API_URL?: string;
    ETHAN_API_URL?: string;
    SUPPORT_AGENT_API_URL?: string;
  }
}

export const API_BASE_URL =
  (typeof window !== 'undefined' && (window.TARS_API_URL || window.ETHAN_API_URL || window.SUPPORT_AGENT_API_URL)) ||
  'http://localhost:5055';
