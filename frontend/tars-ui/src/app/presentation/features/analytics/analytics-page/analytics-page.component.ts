import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { usePage } from '../../../../core/services/page.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  Analytics,
  AnalyticsBreakdown,
  AnalyticsCount,
  AnalyticsDays,
  AnalyticsTotals,
  IconName,
  Project
} from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';

type Metric = 'requests' | 'tokens' | 'latency' | 'errors';
type Dimension = 'model' | 'operation' | 'project';

interface Kpi {
  label: string;
  icon: IconName;
  value: string;
  sub: string;
  delta: number | null;
  /** True when a rise is good news (requests), false when it is bad (errors, latency). */
  upIsGood: boolean;
}

interface ChartBar { x: number; w: number; y1: number; h1: number; y2: number; h2: number; title: string }
interface Tick { y: number; label: string }
interface XLabel { x: number; label: string }

// Chart frame (viewBox 0 0 W H)
const W = 760, H = 230, L = 48, R = 12, T = 14, B = 28;
const PW = W - L - R, PH = H - T - B;
const DAYS: { value: AnalyticsDays; label: string }[] = [
  { value: 1, label: '24 h' },
  { value: 7, label: '7 days' },
  { value: 30, label: '30 days' },
  { value: 90, label: '90 days' }
];
const WEEKDAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const compactFmt = new Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 });

@Component({
  selector: 'app-analytics-page',
  imports: [ClayArtComponent, EmptyStateComponent, IconComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './analytics-page.component.html',
  styleUrl: './analytics-page.component.scss'
})
export class AnalyticsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  protected readonly dayOptions = DAYS;
  protected readonly weekdays = WEEKDAYS;
  protected readonly hours = Array.from({ length: 24 }, (_, h) => h);
  protected readonly viewBox = `0 0 ${W} ${H}`;
  protected readonly plot = { L, T, W: PW, H: PH, bottom: T + PH };

  protected readonly days = signal<AnalyticsDays>(7);
  protected readonly projectId = signal<number | null>(null);
  protected readonly projects = signal<Project[]>([]);
  protected readonly data = signal<Analytics | null>(null);
  protected readonly loading = signal(true);
  protected readonly metric = signal<Metric>('requests');
  protected readonly dimension = signal<Dimension>('model');

  protected readonly hasUsage = computed(() => (this.data()?.overview.current.requests ?? 0) > 0);

  protected readonly kpis = computed<Kpi[]>(() => {
    const d = this.data();
    if (!d) return [];
    const c = d.overview.current, p = d.overview.previous;
    const k = (label: string, icon: IconName, value: string, sub: string, cur: number, prev: number, upIsGood = true): Kpi =>
      ({ label, icon, value, sub, delta: this.delta(cur, prev), upIsGood });
    return [
      k('Gemini requests', 'zap', this.num(c.requests), `${this.num(c.failedRequests)} failed`, c.requests, p.requests),
      k('Total tokens', 'layers', this.num(c.totalTokens), `${this.num(c.promptTokens)} in · ${this.num(c.outputTokens)} out`, c.totalTokens, p.totalTokens),
      k('Success rate', 'checkCircle', `${this.pct(c.successRate)}%`, `${this.num(c.requests - c.failedRequests)} succeeded`, c.successRate, p.successRate),
      k('Avg latency', 'clock', this.ms(c.avgLatencyMs), `p95 ${this.ms(c.p95LatencyMs)}`, c.avgLatencyMs, p.avgLatencyMs, false),
      k('Chat sessions', 'messageSquare', this.num(c.sessions), `${this.num(c.messages)} answers`, c.sessions, p.sessions),
      k('Grounded answers', 'shield', `${this.pct(c.groundedRate)}%`, `${this.num(c.groundedAnswers)} grounded · ${this.num(c.refusedAnswers)} refused`, c.groundedRate, p.groundedRate),
      k('Avg top score', 'sparkles', c.avgTopScore === null ? '—' : c.avgTopScore.toFixed(3), 'retrieval relevance', c.avgTopScore ?? 0, p.avgTopScore ?? 0),
      k('Documents uploaded', 'upload', this.num(c.uploads), `${this.num(d.knowledge.pages)} pages read`, c.uploads, p.uploads)
    ];
  });

  /** Trend chart: area for single metrics, stacked bars for prompt/output tokens. */
  protected readonly chart = computed(() => {
    const d = this.data();
    if (!d || !d.series.length) return null;
    const m = this.metric();
    const s = d.series;
    const values = s.map(p =>
      m === 'requests' ? p.requests : m === 'errors' ? p.errors : m === 'latency' ? p.avgLatencyMs : p.promptTokens + p.outputTokens
    );
    const max = this.niceMax(Math.max(...values, 1));
    const y = (v: number) => T + PH - (v / max) * PH;
    const step = s.length > 1 ? PW / (s.length - 1) : 0;
    const x = (i: number) => (s.length > 1 ? L + i * step : L + PW / 2);

    const ticks: Tick[] = [0, 0.25, 0.5, 0.75, 1].map(f => ({
      y: y(max * f),
      label: m === 'latency' ? this.ms(max * f) : this.num(max * f)
    }));
    const every = Math.max(1, Math.ceil(s.length / 7));
    const slot = PW / s.length;
    const xLabels: XLabel[] = s
      .map((p, i) => ({ i, label: this.bucketLabel(p.bucket, d.range.hourly) }))
      .filter(l => l.i % every === 0)
      .map(l => ({ x: m === 'tokens' ? L + slot * (l.i + 0.5) : x(l.i), label: l.label }));

    let line = '', area = '';
    const bars: ChartBar[] = [];
    if (m === 'tokens') {
      const bw = Math.max(2, slot * 0.62);
      s.forEach((p, i) => {
        const h1 = (p.promptTokens / max) * PH, h2 = (p.outputTokens / max) * PH;
        const bx = L + slot * i + (slot - bw) / 2;
        bars.push({
          x: bx, w: bw, y1: T + PH - h1, h1, y2: T + PH - h1 - h2, h2,
          title: `${this.bucketLabel(p.bucket, d.range.hourly)}: ${this.num(p.promptTokens)} prompt · ${this.num(p.outputTokens)} output`
        });
      });
    } else {
      const pts = values.map((v, i) => `${x(i).toFixed(1)},${y(v).toFixed(1)}`);
      line = 'M' + pts.join(' L');
      area = `${line} L${x(values.length - 1).toFixed(1)},${T + PH} L${x(0).toFixed(1)},${T + PH} Z`;
    }
    const dots = m === 'tokens' ? [] : values.map((v, i) => ({
      cx: x(i), cy: y(v), title: `${this.bucketLabel(s[i].bucket, d.range.hourly)}: ${m === 'latency' ? this.ms(v) : this.num(v)}`
    }));
    const total = values.reduce((a, b) => a + b, 0);
    const peak = Math.max(...values);
    return { ticks, xLabels, line, area, bars, dots, total, peak };
  });

  protected readonly heatmap = computed(() => {
    const d = this.data();
    if (!d) return [];
    const grid = Array.from({ length: 7 }, () => Array(24).fill(0) as number[]);
    for (const c of d.heatmap) grid[(c.weekday + 6) % 7][c.hour] += c.requests; // Monday first
    const max = Math.max(1, ...grid.flat());
    return grid.map((row, r) => ({
      day: WEEKDAYS[r],
      cells: row.map((v, h) => ({ v, level: v ? 0.18 + (v / max) * 0.82 : 0, title: `${WEEKDAYS[r]} ${String(h).padStart(2, '0')}:00 · ${v} requests` }))
    }));
  });

  protected readonly breakdown = computed(() => {
    const d = this.data();
    if (!d) return [];
    const rows: AnalyticsBreakdown[] =
      this.dimension() === 'model' ? d.byModel : this.dimension() === 'operation' ? d.byOperation : d.byProject;
    const total = rows.reduce((a, r) => a + r.requests, 0) || 1;
    return rows.map(r => ({ ...r, share: (r.requests / total) * 100, success: r.requests ? ((r.requests - r.errors) / r.requests) * 100 : 100 }));
  });

  protected readonly donut = computed(() => {
    const c = this.data()?.chat;
    if (!c) return null;
    const total = c.grounded + c.refused;
    const circ = 2 * Math.PI * 52;
    const g = total ? (c.grounded / total) * circ : 0;
    return { total, circ, grounded: g, refused: circ - g, rate: total ? (c.grounded / total) * 100 : 0 };
  });

  constructor() {
    usePage({ section: 'Workspace', title: 'Analytics' });
    void this.init();
  }

  private async init(): Promise<void> {
    try {
      this.projects.set(await this.api.projects());
    } catch {
      /* filter just shows "All projects" */
    }
    await this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.data.set(await this.api.analytics(this.days(), this.projectId()));
    } catch (e) {
      this.toast.error('Could not load analytics', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected setDays(d: AnalyticsDays): void {
    if (d === this.days()) return;
    this.days.set(d);
    void this.load();
  }

  protected setProject(value: string): void {
    this.projectId.set(value ? Number(value) : null);
    void this.load();
  }

  // ---------- template helpers ----------
  protected bars(rows: AnalyticsCount[] | { label: string; count: number }[]): { key: string; count: number; pct: number }[] {
    const list = rows.map(r => ({ key: 'key' in r ? r.key : r.label, count: r.count }));
    const max = Math.max(1, ...list.map(r => r.count));
    return list.map(r => ({ ...r, pct: (r.count / max) * 100 }));
  }

  protected num(v: number): string {
    return Math.abs(v) >= 10000 ? compactFmt.format(v) : Math.round(v).toLocaleString();
  }

  protected pct(v: number): string {
    return v >= 99.95 || v === 0 ? v.toFixed(0) : v.toFixed(1);
  }

  protected ms(v: number): string {
    return v >= 1000 ? `${(v / 1000).toFixed(v >= 10000 ? 0 : 1)} s` : `${Math.round(v)} ms`;
  }

  protected bytes(v: number): string {
    if (v < 1024) return `${v} B`;
    const units = ['KB', 'MB', 'GB'];
    let n = v / 1024, i = 0;
    while (n >= 1024 && i < units.length - 1) { n /= 1024; i++; }
    return `${n.toFixed(n >= 100 ? 0 : 1)} ${units[i]}`;
  }

  protected time(iso: string): string {
    return new Date(iso).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
  }

  protected deltaClass(k: Kpi): string {
    if (k.delta === null || Math.abs(k.delta) < 0.5) return 'flat';
    return (k.delta > 0) === k.upIsGood ? 'good' : 'bad';
  }

  private delta(cur: number, prev: number): number | null {
    if (!prev) return cur ? null : 0;
    return ((cur - prev) / prev) * 100;
  }

  private niceMax(v: number): number {
    const p = Math.pow(10, Math.floor(Math.log10(v)));
    const n = v / p;
    return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * p;
  }

  private bucketLabel(iso: string, hourly: boolean): string {
    const dt = new Date(iso);
    return hourly
      ? `${String(dt.getHours()).padStart(2, '0')}:00`
      : dt.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
  }

  protected abs(v: number): number {
    return Math.abs(v);
  }
}
