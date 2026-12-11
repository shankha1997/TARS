export type Tone = 'success' | 'warning' | 'danger' | 'info' | 'neutral';

interface Meta { label: string; tone: Tone; live?: boolean; }

const STATUS: Record<string, Meta> = {
  New: { label: 'New', tone: 'info', live: true },
  Analyzing: { label: 'Analyzing', tone: 'info', live: true },
  Reproducing: { label: 'Reproducing', tone: 'info', live: true },
  AwaitingFix: { label: 'Awaiting fix', tone: 'warning' },
  RetestQueued: { label: 'Retest queued', tone: 'info', live: true },
  Retesting: { label: 'Retesting', tone: 'info', live: true },
  PendingUserConfirm: { label: 'Awaiting reporter', tone: 'warning' },
  NeedsMoreInfo: { label: 'Needs info', tone: 'warning' },
  ExpectedBehaviorClosed: { label: 'Closed · as designed', tone: 'success' },
  ChangeRequestRouted: { label: 'Routed to lead', tone: 'neutral' },
  Closed: { label: 'Closed', tone: 'success' },
  NoIssueFound: { label: 'No issue found', tone: 'success' },
  Escalated: { label: 'Escalated', tone: 'danger' },
  WontFix: { label: "Won't fix", tone: 'neutral' },
  Error: { label: 'Error', tone: 'danger' },
  SupportToolIssue: { label: 'Support tool issue', tone: 'warning' }
};

const TRIAGE: Record<string, Meta> = {
  ExpectedBehavior: { label: 'Expected behavior', tone: 'success' },
  ChangeRequest: { label: 'Change request', tone: 'neutral' },
  Bug: { label: 'Bug', tone: 'danger' },
  SupportTool: { label: 'Support tool', tone: 'warning' },
  ReadOnly: { label: 'Read-only', tone: 'info' },
  WriteDestructive: { label: 'Write / destructive', tone: 'neutral' }
};

export function statusMeta(status: string | null | undefined): Meta {
  return (status && STATUS[status]) || { label: status || '—', tone: 'neutral' };
}

export function triageMeta(value: string | null | undefined): Meta {
  return (value && TRIAGE[value]) || { label: value || 'Pending', tone: 'neutral' };
}

export const TERMINAL_STATUSES = ['ExpectedBehaviorClosed', 'ChangeRequestRouted', 'Closed', 'NoIssueFound', 'WontFix', 'SupportToolIssue'];
export const IN_FLIGHT_STATUSES = ['New', 'Analyzing', 'Reproducing', 'RetestQueued', 'Retesting'];

export function isOpen(status: string): boolean { return !TERMINAL_STATUSES.includes(status); }

/** Parses API timestamps (UTC without zone suffix) into Date. */
export function toDate(value: string | null | undefined): Date | null {
  if (!value) return null;
  const v = /[zZ]|[+-]\d\d:?\d\d$/.test(value) ? value : value + 'Z';
  const d = new Date(v);
  return isNaN(d.getTime()) ? null : d;
}

export function timeAgo(value: string | null | undefined): string {
  const d = toDate(value);
  if (!d) return '—';
  const s = Math.round((Date.now() - d.getTime()) / 1000);
  if (s < 45) return 'just now';
  const m = Math.round(s / 60); if (m < 60) return `${m}m ago`;
  const h = Math.round(m / 60); if (h < 24) return `${h}h ago`;
  const days = Math.round(h / 24); if (days < 30) return `${days}d ago`;
  return d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}

export function fullDate(value: string | null | undefined): string {
  const d = toDate(value);
  return d ? d.toLocaleString(undefined, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—';
}

export function initials(name: string | null | undefined): string {
  return (name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0]!.toUpperCase()).join('');
}
