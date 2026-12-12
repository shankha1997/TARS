import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { errorMessage } from '../../core/http-error.interceptor';
import {
  AiKeyValidationResult, AiSettings, ModelTierLimits, Project, QuotaTier, UsageSummary,
  VectorSettings, VectorVerifyResult
} from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';

@Component({
  selector: 'app-settings-page',
  imports: [FormsModule, IconComponent, SkeletonComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>AI Settings &amp; Usage</h1>
        <p>Manage your DPAPI-encrypted Gemini API key, configure model/analysis defaults and quota limits, inspect live remaining usage, and verify Qdrant Cloud connectivity.</p>
      </div>

      @if (loading()) {
        <div class="card"><app-skeleton [rows]="5" /></div>
      } @else {
        <div class="stack lg">
          <!-- 1. Gemini API Key Manager + Model Profiles -->
          <div class="grid-2">
            <section class="card">
              <div class="card-header">
                <div>
                  <div class="card-title">Gemini API Key Manager</div>
                  <div class="card-subtitle">Encrypted at rest via Windows DPAPI; never stored in plaintext.</div>
                </div>
                @if (settings(); as s) {
                  @if (s.hasApiKey && s.isValidated) {
                    <span class="pill success live"><span class="dot"></span>Validated</span>
                  } @else if (s.hasApiKey) {
                    <span class="pill warning"><span class="dot"></span>Unverified</span>
                  } @else {
                    <span class="pill danger"><span class="dot"></span>Not Set (Mock)</span>
                  }
                }
              </div>

              <div class="card-body stack">
                @if (settings(); as s) {
                  <div class="key-status-box">
                    <span class="xs muted">Stored Key</span>
                    <div class="row between" style="margin-top:4px">
                      <span class="mono strong">{{ s.hasApiKey ? '••••••••••••' + (s.apiKeyLast4 || '****') : 'None configured' }}</span>
                      @if (s.lastValidatedAt) {
                        <span class="xs muted">Verified {{ s.lastValidatedAt | timeAgo }}</span>
                      }
                    </div>
                  </div>
                }

                <div class="field">
                  <label class="label" for="ai-key-input">Update Gemini API Key</label>
                  <div class="input-wrap">
                    <input id="ai-key-input" class="input mono" [type]="showKey() ? 'text' : 'password'"
                           [(ngModel)]="apiKeyInput" placeholder="Paste new AIza... key (leave blank to keep existing)" autocomplete="off" />
                    <button type="button" class="btn btn-ghost btn-icon btn-sm input-action" (click)="showKey.set(!showKey())"
                            [attr.aria-label]="showKey() ? 'Hide API key' : 'Show API key'">
                      <app-icon [name]="showKey() ? 'eyeOff' : 'eye'" [size]="14" />
                    </button>
                  </div>
                </div>

                <div class="btn-group">
                  <button type="button" class="btn btn-primary" (click)="saveAndValidate()" [disabled]="savingKey()">
                    @if (savingKey()) { <span class="spinner"></span> } @else { <app-icon name="zap" [size]="14" /> }
                    {{ apiKeyInput.trim() ? 'Save & Validate Key' : 'Test Connection' }}
                  </button>
                  @if (settings()?.hasApiKey) {
                    <button type="button" class="btn btn-danger" (click)="clearKey()" [disabled]="savingKey()">Clear Key</button>
                  }
                </div>

                @if (validation(); as v) {
                  <div class="callout" [class.success]="v.valid" [class.danger]="!v.valid">
                    <app-icon [name]="v.valid ? 'checkCircle' : 'alert'" class="callout-icon" />
                    <div class="grow">
                      <h4>{{ v.valid ? 'Live Gemini Connection Verified' : 'Validation Failed' }}</h4>
                      <p>{{ v.message }}</p>
                      @if (v.discoveredModels.length > 0) {
                        <div class="discovered-chips">
                          @for (m of v.discoveredModels.slice(0, 12); track m) {
                            <span class="code-chip">{{ m }}</span>
                          }
                        </div>
                      }
                    </div>
                  </div>
                }
              </div>
            </section>

            <!-- 2. Model & Analysis Profiles + Vector DB Panel -->
            <section class="stack">
              <div class="card">
                <div class="card-header">
                  <div>
                    <div class="card-title">Model &amp; Analysis Profiles</div>
                    <div class="card-subtitle">Global defaults used when projects inherit settings.</div>
                  </div>
                  <button type="button" class="btn btn-tonal btn-sm" (click)="saveProfiles()" [disabled]="savingProfiles()">
                    @if (savingProfiles()) { <span class="spinner"></span> } Save Profiles
                  </button>
                </div>
                <div class="card-body stack">
                  <div class="grid-2">
                    <div class="field">
                      <label class="label" for="ai-def-model">Default Chat Model</label>
                      <select id="ai-def-model" class="select" [(ngModel)]="defaultModel">
                        @for (m of chatModels(); track m.modelId) {
                          <option [value]="m.modelId">{{ m.displayName }} ({{ m.tierSummary }})</option>
                        }
                      </select>
                    </div>
                    <div class="field">
                      <label class="label" for="ai-def-mode">Default Analysis Mode</label>
                      <select id="ai-def-mode" class="select" [(ngModel)]="defaultMode">
                        <option value="Fast">Fast (TopK 6 · Flash-Lite)</option>
                        <option value="Balanced">Balanced (TopK 8 · 3.8 Flash)</option>
                        <option value="Deep">Deep Analysis (TopK 12 · 4 Hydrogen)</option>
                        <option value="StrictVisual">Precision &amp; Visual (TopK 14 · 4 Neon)</option>
                      </select>
                    </div>
                  </div>

                  <div class="grid-2">
                    <div class="field">
                      <label class="label" for="ai-embed-model">Embedding Model</label>
                      <input id="ai-embed-model" class="input mono" [(ngModel)]="embeddingModel" />
                    </div>
                    <div class="field">
                      <label class="label" for="ai-quota-tier">Quota Tier</label>
                      <select id="ai-quota-tier" class="select" [(ngModel)]="quotaTier" (ngModelChange)="onTierChanged($event)">
                        <option value="Free">Free Tier</option>
                        <option value="Paid">Paid Tier</option>
                        <option value="Custom">Custom Limits</option>
                      </select>
                    </div>
                  </div>
                </div>
              </div>

              <!-- Vector Database Panel -->
              <div class="card">
                <div class="card-header">
                  <div>
                    <div class="card-title">Vector Database (Qdrant Cloud)</div>
                    <div class="card-subtitle">
                      DPAPI-encrypted API key storage · Collection:
                      <span class="mono">{{ vectorSettings()?.collectionName || status.summary()?.vectorStore?.collectionName || 'tars_brd_chunks' }}</span>
                    </div>
                  </div>
                  @if (status.summary()?.vectorStore; as v) {
                    <span class="pill" [class.success]="v.connected" [class.warning]="v.enabled && v.hasToken && !v.connected" [class.neutral]="!v.enabled || !v.hasToken">
                      <span class="dot"></span>
                      {{ v.connected ? 'Connected' : !v.enabled ? 'SQL Fallback' : !v.hasToken ? 'API Key Not Set' : 'Offline (SQL Fallback)' }}
                    </span>
                  }
                </div>
                <div class="card-body stack">
                  @if (vectorSettings(); as vs) {
                    <div class="key-status-box">
                      <div class="row between">
                        <span class="xs muted">
                          Stored API Key
                          @if (vs.hasToken) {
                            <span class="code-chip">{{ vs.tokenSource === 'UiDpapi' ? 'DPAPI' : vs.tokenSource }}</span>
                          }
                        </span>
                        <span class="xs muted tnum">
                          <span class="strong">{{ status.summary()?.vectorStore?.pointCount ?? 0 }}</span> points · {{ status.summary()?.chunks ?? 0 }} SQL chunks
                        </span>
                      </div>
                      <div class="row between token-meta-row">
                        <span class="mono strong">{{ vs.hasToken ? '••••••••••••' + (vs.tokenLast4 || '****') : 'None configured (SQL lexical RAG active)' }}</span>
                        @if (vs.lastValidatedAt) {
                          <span class="xs muted">Verified {{ vs.lastValidatedAt | timeAgo }}</span>
                        }
                      </div>
                    </div>
                  }

                  <div class="field">
                    <label class="label" for="qdrant-token-input">Qdrant Cloud API Key</label>
                    <div class="input-wrap">
                      <input id="qdrant-token-input" class="input mono" [type]="showVectorToken() ? 'text' : 'password'"
                             [(ngModel)]="vectorTokenInput" placeholder="Paste Qdrant API key (leave blank to keep existing)" autocomplete="off" />
                      <button type="button" class="btn btn-ghost btn-icon btn-sm input-action" (click)="showVectorToken.set(!showVectorToken())"
                              [attr.aria-label]="showVectorToken() ? 'Hide Qdrant API key' : 'Show Qdrant API key'">
                        <app-icon [name]="showVectorToken() ? 'eyeOff' : 'eye'" [size]="14" />
                      </button>
                    </div>
                  </div>

                  <div class="cluster-bar">
                    <button type="button" class="btn btn-ghost btn-sm" (click)="showVectorCluster.set(!showVectorCluster())">
                      <app-icon [name]="showVectorCluster() ? 'chevronUp' : 'chevronDown'" [size]="13" />
                      Cluster Settings
                    </button>
                    <label class="cluster-enable xs muted">
                      <input type="checkbox" [(ngModel)]="vectorEnabled" />
                      <span>Enable Qdrant Vector Search</span>
                    </label>
                  </div>

                  @if (showVectorCluster()) {
                    <div class="stack cluster-fields">
                      <div class="field">
                        <label class="label" for="qdrant-endpoint-input">Cluster URL (HTTPS)</label>
                        <input id="qdrant-endpoint-input" class="input mono" [(ngModel)]="vectorEndpoint"
                               placeholder="https://<cluster>.cloud.qdrant.io" />
                      </div>
                      <div class="field">
                        <label class="label" for="qdrant-col-input">Collection Name</label>
                        <input id="qdrant-col-input" class="input mono" [(ngModel)]="vectorCollection" placeholder="tars_brd_chunks" />
                      </div>
                    </div>
                  }

                  <div class="btn-group">
                    <button type="button" class="btn btn-primary btn-sm" (click)="saveAndVerifyVector()" [disabled]="savingVector() || verifyingVector()">
                      @if (savingVector() || verifyingVector()) { <span class="spinner"></span> } @else { <app-icon name="shield" [size]="13" /> }
                      {{ vectorTokenInput.trim() || hasClusterChanges() ? 'Save & Verify' : 'Verify Read-Only' }}
                    </button>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="syncAllVectors()"
                            [disabled]="syncingVectors() || !vectorEnabled"
                            title="Upsert all indexed SQL chunks into Qdrant Cloud">
                      @if (syncingVectors()) { <span class="spinner"></span> } @else { <app-icon name="database" [size]="13" /> }
                      Sync All to Qdrant
                    </button>
                    @if (vectorSettings()?.tokenSource === 'UiDpapi') {
                      <button type="button" class="btn btn-danger btn-sm" (click)="clearVectorToken()" [disabled]="savingVector()">Clear Key</button>
                    }
                  </div>

                  @if (vectorVerify(); as vr) {
                    <div class="callout" [class.success]="vr.connected" [class.danger]="!vr.connected">
                      <app-icon [name]="vr.connected ? 'checkCircle' : 'alert'" class="callout-icon" />
                      <div>
                        <h4>{{ vr.connected ? ('Connected · ' + vr.collectionCount + ' collection(s)') : (vr.errorCategory || 'Connection Check Failed') }}</h4>
                        <p>{{ vr.message }}@if (vr.blockedStep) { <span class="mono xs"> (Blocked step: {{ vr.blockedStep }})</span> }</p>
                      </div>
                    </div>
                  } @else if (vectorSettings() && !vectorSettings()!.hasToken && vectorEnabled) {
                    <div class="callout info">
                      <app-icon name="info" class="callout-icon" />
                      <div>
                        <h4>SQL Lexical RAG Active</h4>
                        <p>Paste your Qdrant Cloud API key above and click <strong>Save &amp; Verify</strong> to enable Qdrant semantic vector retrieval, or keep running locally via SQL fallback.</p>
                      </div>
                    </div>
                  }
                  @if (vectorSyncError(); as syncErr) {
                    <div class="callout warning">
                      <app-icon name="alert" class="callout-icon" />
                      <div>
                        <h4>Qdrant Sync Blocked</h4>
                        <p>{{ syncErr }}</p>
                      </div>
                    </div>
                  }
                </div>
              </div>
            </section>
          </div>

          <!-- 3. Editable Per-Model Quota Limits -->
          <section class="card">
            <div class="card-header">
              <div>
                <div class="card-title">Per-Model Quota Limits ({{ quotaTier }})</div>
                <div class="card-subtitle">Edit RPM, RPD, or TPM to match your Google AI Studio / Vertex tier for accurate remaining quota calculations.</div>
              </div>
              <button type="button" class="btn btn-secondary btn-sm" (click)="saveLimits()" [disabled]="savingProfiles()">Save Limits</button>
            </div>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Model</th><th>Role / Mode</th><th class="tnum">RPM</th><th class="tnum">RPD</th><th class="tnum">TPM</th></tr></thead>
                <tbody>
                  @for (m of editableModels(); track m.modelId) {
                    <tr>
                      <td>
                        <div class="cell-title">{{ m.displayName }}</div>
                        <div class="cell-sub mono">{{ m.modelId }}</div>
                      </td>
                      <td><span class="pill accent">{{ m.isEmbedding ? 'Embeddings' : m.recommendedMode }}</span></td>
                      <td><input type="number" class="input mono limit-inp" [ngModel]="limitOf(m.modelId, 'rpm')" (ngModelChange)="setLimit(m.modelId, 'rpm', $event)" /></td>
                      <td><input type="number" class="input mono limit-inp" [ngModel]="limitOf(m.modelId, 'rpd')" (ngModelChange)="setLimit(m.modelId, 'rpd', $event)" /></td>
                      <td><input type="number" class="input mono limit-inp" [ngModel]="limitOf(m.modelId, 'tpm')" (ngModelChange)="setLimit(m.modelId, 'tpm', $event)" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </section>

          <!-- 4. Usage & Remaining Quota Dashboard -->
          @if (usage(); as u) {
            <section class="card">
              <div class="card-header">
                <div>
                  <div class="card-title">Usage &amp; Remaining Quota Telemetry</div>
                  <div class="card-subtitle">Live rolling 1-minute (RPM/TPM) and daily UTC (RPD) usage computed from <span class="mono">ApiUsageLogs</span>.</div>
                </div>
                <div class="row" style="gap:8px">
                  <select class="select filter-sel" [(ngModel)]="usageProjectId" (ngModelChange)="reloadUsage()" aria-label="Filter usage by project">
                    <option [ngValue]="null">All Projects</option>
                    @for (p of projects(); track p.projectId) { <option [ngValue]="p.projectId">{{ p.projectCode }}</option> }
                  </select>
                  <select class="select filter-sel" [(ngModel)]="usageDays" (ngModelChange)="reloadUsage()" aria-label="Usage window">
                    <option [ngValue]="7">Last 7 days</option>
                    <option [ngValue]="14">Last 14 days</option>
                    <option [ngValue]="30">Last 30 days</option>
                  </select>
                  <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="reloadUsage()" aria-label="Refresh usage"><app-icon name="refresh" [size]="14" /></button>
                </div>
              </div>

              <div class="card-body stack lg">
                <div class="stat-grid">
                  <div class="stat">
                    <div class="stat-label">Requests ({{ usageDays }}d)</div>
                    <div class="stat-value tnum">{{ u.totalRequests }}</div>
                  </div>
                  <div class="stat">
                    <div class="stat-label">Total Tokens ({{ usageDays }}d)</div>
                    <div class="stat-value tnum">{{ u.totalTokens.toLocaleString() }}</div>
                  </div>
                  <div class="stat">
                    <div class="stat-label">Avg Latency</div>
                    <div class="stat-value tnum">{{ u.avgLatencyMs }} <span class="small muted">ms</span></div>
                  </div>
                  <div class="stat">
                    <div class="stat-label">Failed Calls</div>
                    <div class="stat-value tnum">{{ u.errorCount }}</div>
                  </div>
                </div>

                <!-- Per-Model Quota Bars -->
                <div class="grid-3">
                  @for (mq of u.models; track mq.modelId) {
                    <div class="quota-card">
                      <div class="row between">
                        <span class="strong small truncate" [title]="mq.modelId">{{ mq.displayName }}</span>
                        @if (mq.isRateLimited) {
                          <span class="pill danger"><span class="dot"></span>{{ mq.cooldownSecondsRemaining > 0 ? mq.cooldownSecondsRemaining + 's' : 'Limit' }}</span>
                        } @else {
                          <span class="code-chip tnum">{{ mq.remainingRpdPercent }}%</span>
                        }
                      </div>
                      <div class="meter-track" style="margin:8px 0">
                        <div class="meter-fill" [class.warn]="mq.remainingRpdPercent < 30 && mq.remainingRpdPercent >= 10"
                             [class.danger]="mq.remainingRpdPercent < 10" [style.width.%]="mq.remainingRpdPercent"></div>
                      </div>
                      <div class="xs muted tnum row between">
                        <span>RPD: {{ mq.remainingRpd }}/{{ mq.limitRpd }} left</span>
                        <span>RPM: {{ mq.remainingRpm }}/{{ mq.limitRpm }}</span>
                      </div>
                      <div class="xs muted tnum" style="margin-top:4px">
                        Today: {{ mq.usedTodayRequests }} req · {{ mq.usedTodayTokens.toLocaleString() }} tok
                      </div>
                    </div>
                  }
                </div>

                <!-- Lightweight Pure SVG Token/Request Chart -->
                @if (u.dailySeries.length > 0) {
                  <div class="chart-box">
                    <div class="row between" style="margin-bottom:8px">
                      <span class="section-label">Daily Tokens &amp; Requests ({{ usageDays }}d)</span>
                      <span class="xs muted tnum">Max {{ maxDailyTokens().toLocaleString() }} tokens/day</span>
                    </div>
                    <svg class="usage-svg" viewBox="0 0 760 150" preserveAspectRatio="xMidYMid meet" role="img" aria-label="Daily token usage chart">
                      <line x1="20" y1="22" x2="740" y2="22" class="svg-grid" />
                      <line x1="20" y1="68" x2="740" y2="68" class="svg-grid" />
                      <line x1="20" y1="114" x2="740" y2="114" class="svg-axis" />
                      @for (bar of chartBars(); track bar.date) {
                        <rect [attr.x]="bar.x" [attr.y]="bar.y" [attr.width]="bar.w" [attr.height]="bar.h" rx="4" class="svg-bar">
                          <title>{{ bar.date }}: {{ bar.tokens.toLocaleString() }} tokens · {{ bar.requests }} requests</title>
                        </rect>
                        <text [attr.x]="bar.x + bar.w / 2" [attr.y]="bar.y - 5" text-anchor="middle" class="svg-val">{{ bar.tokens.toLocaleString() }}</text>
                        <text [attr.x]="bar.x + bar.w / 2" y="136" text-anchor="middle" class="svg-lbl">{{ bar.shortDate }}</text>
                      }
                    </svg>
                  </div>
                }

                <!-- Per-Project Consumption Table -->
                @if (u.byProject.length > 0) {
                  <div class="table-wrap" style="border:1px solid var(--border);border-radius:var(--r-md)">
                    <table class="table">
                      <thead><tr><th>Project</th><th class="tnum">Requests</th><th class="tnum">Total Tokens</th><th class="tnum">Avg Latency</th></tr></thead>
                      <tbody>
                        @for (pr of u.byProject; track pr.projectCode) {
                          <tr>
                            <td><span class="code-chip">{{ pr.projectCode }}</span>&nbsp;&nbsp;<span class="strong">{{ pr.projectName }}</span></td>
                            <td class="tnum">{{ pr.requests }}</td>
                            <td class="tnum">{{ pr.tokens.toLocaleString() }}</td>
                            <td class="tnum">{{ pr.avgLatencyMs }} ms</td>
                          </tr>
                        }
                      </tbody>
                    </table>
                  </div>
                }
              </div>
            </section>
          }
        </div>
      }
    </div>
  `,
  styles: [`
    .key-status-box { padding: 10px 12px; border-radius: var(--r-sm); background: var(--subtle); border: 1px solid var(--border); }
    .token-meta-row { margin-top: 4px; }
    .cluster-bar { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
    .cluster-enable { display: inline-flex; align-items: center; gap: 6px; cursor: pointer; }
    .cluster-fields { padding: 10px 12px; border-radius: var(--r-sm); background: var(--subtle); border: 1px solid var(--border); }
    .btn-group { display: flex; gap: 8px; flex-wrap: wrap; }
    .discovered-chips { display: flex; gap: 6px; flex-wrap: wrap; margin-top: 8px; }
    .limit-inp { width: 110px; height: 30px; }
    .filter-sel { width: auto; min-width: 140px; height: 30px; }
    .quota-card { padding: 12px 14px; border-radius: var(--r-md); background: var(--subtle); border: 1px solid var(--border); }
    .chart-box { padding: 14px; border-radius: var(--r-md); background: var(--subtle); border: 1px solid var(--border); }
    .usage-svg { width: 100%; max-width: 760px; height: auto; aspect-ratio: 760 / 150; display: block; margin: 0 auto; }
    .svg-grid { stroke: var(--border); stroke-width: 1; stroke-dasharray: 3 4; }
    .svg-axis { stroke: var(--border-strong); stroke-width: 1; }
    .svg-bar { fill: var(--accent); opacity: 0.88; transition: opacity .15s; }
    .svg-bar:hover { opacity: 1; fill: var(--indigo); }
    .svg-val { fill: var(--ink-2); font-size: 10px; font-weight: 600; font-family: var(--mono); }
    .svg-lbl { fill: var(--ink-3); font-size: 11px; font-family: var(--mono); }
  `]
})
export class SettingsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  protected readonly status = inject(SetupStatusService);

  protected readonly loading = signal(true);
  protected readonly settings = signal<AiSettings | null>(null);
  protected readonly usage = signal<UsageSummary | null>(null);
  protected readonly projects = signal<Project[]>([]);
  protected readonly validation = signal<AiKeyValidationResult | null>(null);
  protected readonly vectorSettings = signal<VectorSettings | null>(null);

  protected readonly showKey = signal(false);
  protected readonly showVectorToken = signal(false);
  protected readonly showVectorCluster = signal(false);
  protected readonly savingKey = signal(false);
  protected readonly savingVector = signal(false);
  protected readonly savingProfiles = signal(false);
  protected readonly syncingVectors = signal(false);
  protected readonly verifyingVector = signal(false);
  protected readonly vectorVerify = signal<VectorVerifyResult | null>(null);
  protected readonly vectorSyncError = signal<string | null>(null);

  protected apiKeyInput = '';
  protected vectorTokenInput = '';
  protected vectorEnabled = true;
  protected vectorEndpoint = '';
  protected vectorCollection = 'tars_brd_chunks';
  protected defaultModel = 'gemini-3.8-flash';
  protected defaultMode = 'Balanced';
  protected embeddingModel = 'gemini-embedding-001';
  protected quotaTier: QuotaTier = 'Free';
  protected editableLimits: Record<string, ModelTierLimits> = {};
  protected usageProjectId: number | null = null;
  protected usageDays = 7;

  protected readonly chatModels = computed(() => (this.settings()?.availableModels ?? []).filter(m => !m.isEmbedding));
  protected readonly editableModels = computed(() => this.settings()?.availableModels ?? []);
  protected readonly maxDailyTokens = computed(() => {
    const rows = this.usage()?.dailySeries ?? [];
    return Math.max(1, ...rows.map(r => r.tokens));
  });

  protected readonly chartBars = computed(() => {
    const rows = this.usage()?.dailySeries ?? [];
    if (rows.length === 0) return [];
    const maxTok = this.maxDailyTokens();
    const plotW = 720;
    const slotCount = Math.max(rows.length, 7);
    const slotW = plotW / slotCount;
    const barW = Math.min(36, Math.max(14, slotW * 0.42));
    return rows.map((r, i) => {
      const h = Math.max(6, Math.round((r.tokens / maxTok) * 84));
      const x = Math.round(20 + i * slotW + (slotW - barW) / 2);
      const y = 114 - h;
      return { date: r.date, shortDate: r.date.slice(5), tokens: r.tokens, requests: r.requests, x, y, w: Math.round(barW), h };
    });
  });

  constructor() {
    usePage({ section: 'System', title: 'AI Settings & Usage' });
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const [s, u, p, vs] = await Promise.all([
        this.api.aiSettings(),
        this.api.usageSummary(this.usageProjectId, this.usageDays),
        this.api.projects(),
        this.api.vectorSettings()
      ]);
      this.applySettings(s);
      this.applyVectorSettings(vs);
      this.usage.set(u);
      this.projects.set(p);
    } catch (e) {
      this.toast.error('Could not load AI settings', e);
    } finally {
      this.loading.set(false);
    }
  }

  private applyVectorSettings(vs: VectorSettings): void {
    this.vectorSettings.set(vs);
    this.vectorEnabled = vs.enabled;
    this.vectorEndpoint = vs.endpoint;
    this.vectorCollection = vs.collectionName;
  }

  protected hasClusterChanges(): boolean {
    const cur = this.vectorSettings();
    if (!cur) return false;
    return this.vectorEnabled !== cur.enabled
      || this.vectorEndpoint.trim().replace(/\/+$/, '') !== cur.endpoint
      || this.vectorCollection.trim() !== cur.collectionName;
  }

  private applySettings(s: AiSettings): void {
    this.settings.set(s);
    this.defaultModel = s.defaultModel;
    this.defaultMode = s.defaultAnalysisMode;
    this.embeddingModel = s.embeddingModel;
    this.quotaTier = (s.quotaTier as QuotaTier) || 'Free';
    const nextLimits: Record<string, ModelTierLimits> = {};
    for (const m of s.availableModels) {
      nextLimits[m.modelId] = { ...m.effectiveLimits };
    }
    this.editableLimits = nextLimits;
  }

  protected limitOf(modelId: string, field: keyof ModelTierLimits): number {
    return this.editableLimits[modelId]?.[field] ?? 0;
  }

  protected setLimit(modelId: string, field: keyof ModelTierLimits, val: number): void {
    const cur = this.editableLimits[modelId] ?? { rpm: 10, rpd: 250, tpm: 250000 };
    this.editableLimits[modelId] = { ...cur, [field]: Math.max(0, Number(val) || 0) };
  }

  protected async saveAndValidate(): Promise<void> {
    if (this.savingKey()) return;
    this.savingKey.set(true);
    try {
      const entered = this.apiKeyInput.trim();
      if (entered) {
        const check = await this.api.validateAiKey(entered);
        this.validation.set(check);
        if (!check.valid) {
          this.toast.error('Invalid Gemini API key', check.message);
          return;
        }
        await this.api.saveAiSettings({ apiKey: entered });
        this.apiKeyInput = '';
      }
      const savedCheck = await this.api.validateAiKey(null);
      this.validation.set(savedCheck);
      const updated = await this.api.aiSettings();
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      if (savedCheck.valid) this.toast.success('Gemini API validated', savedCheck.message);
      else this.toast.error('Gemini API check failed', savedCheck.message);
    } catch (e) {
      this.toast.error('Could not validate key', e);
    } finally {
      this.savingKey.set(false);
    }
  }

  protected async clearKey(): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Clear stored Gemini API key?',
      message: 'TARS will switch to local deterministic Mock mode until a new API key is configured.',
      confirmLabel: 'Clear Key',
      danger: true
    });
    if (!ok) return;
    this.savingKey.set(true);
    try {
      const updated = await this.api.saveAiSettings({ clearApiKey: true });
      this.applySettings(updated);
      this.validation.set(null);
      await this.status.refresh();
      this.toast.info('API key cleared', 'Mock fallback mode active.');
    } catch (e) {
      this.toast.error('Could not clear key', e);
    } finally {
      this.savingKey.set(false);
    }
  }

  protected async onTierChanged(tier: QuotaTier): Promise<void> {
    this.quotaTier = tier;
    if (tier !== 'Custom') {
      await this.saveProfiles(false);
    }
  }

  protected async saveProfiles(clearCustomLimits = false): Promise<void> {
    if (this.savingProfiles()) return;
    this.savingProfiles.set(true);
    try {
      const updated = await this.api.saveAiSettings({
        defaultModel: this.defaultModel,
        defaultAnalysisMode: this.defaultMode,
        embeddingModel: this.embeddingModel,
        quotaTier: this.quotaTier,
        modelLimits: this.quotaTier === 'Custom' ? this.editableLimits : clearCustomLimits ? {} : undefined
      });
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      this.toast.success('AI profile saved');
    } catch (e) {
      this.toast.error('Could not save profile', e);
    } finally {
      this.savingProfiles.set(false);
    }
  }

  protected async saveLimits(): Promise<void> {
    if (this.savingProfiles()) return;
    this.savingProfiles.set(true);
    try {
      this.quotaTier = 'Custom';
      const updated = await this.api.saveAiSettings({
        quotaTier: 'Custom',
        modelLimits: this.editableLimits
      });
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      this.toast.success('Custom model limits saved');
    } catch (e) {
      this.toast.error('Could not save limits', e);
    } finally {
      this.savingProfiles.set(false);
    }
  }

  protected async reloadUsage(): Promise<void> {
    try {
      this.usage.set(await this.api.usageSummary(this.usageProjectId, this.usageDays));
    } catch (e) {
      this.toast.error('Could not load usage telemetry', e);
    }
  }

  protected async saveAndVerifyVector(): Promise<void> {
    if (this.savingVector() || this.verifyingVector()) return;
    const entered = this.vectorTokenInput.trim();
    const changed = this.hasClusterChanges();
    if (!entered && !changed) {
      await this.verifyVector();
      return;
    }

    this.savingVector.set(true);
    this.vectorSyncError.set(null);
    try {
      if (entered) {
        const probe = await this.api.validateVectorSettings({
          token: entered,
          endpoint: this.vectorEndpoint.trim(),
          collectionName: this.vectorCollection.trim()
        });
        this.vectorVerify.set(probe);
        if (!probe.connected) {
          this.toast.error(probe.errorCategory || 'Qdrant API key validation failed', probe.message);
          return;
        }
      }

      const saved = await this.api.saveVectorSettings({
        token: entered || undefined,
        enabled: this.vectorEnabled,
        endpoint: this.vectorEndpoint.trim(),
        collectionName: this.vectorCollection.trim()
      });
      this.applyVectorSettings(saved);
      this.vectorTokenInput = '';

      if (saved.enabled) {
        const check = await this.api.verifyVectorConnection();
        this.vectorVerify.set(check);
        if (check.connected)
          this.toast.success('Qdrant Cloud verified', `${check.collectionCount} collection(s)`);
        else
          this.toast.error(check.errorCategory || 'Qdrant check failed', check.message);
      } else {
        this.vectorVerify.set(null);
        this.toast.success('Vector settings saved');
      }
      await this.status.refresh();
    } catch (e) {
      this.toast.error('Could not save Qdrant settings', e);
    } finally {
      this.savingVector.set(false);
    }
  }

  protected async clearVectorToken(): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Clear stored Qdrant API key?',
      message: 'TARS will use SQL lexical fallback retrieval until a Qdrant API key or QDRANT_API_KEY environment variable is configured.',
      confirmLabel: 'Clear Key',
      danger: true
    });
    if (!ok) return;

    this.savingVector.set(true);
    try {
      const saved = await this.api.saveVectorSettings({ clearToken: true });
      this.applyVectorSettings(saved);
      this.vectorTokenInput = '';
      this.vectorVerify.set(null);
      this.vectorSyncError.set(null);
      await this.status.refresh();
      this.toast.info('Qdrant API key cleared', 'SQL lexical RAG fallback active.');
    } catch (e) {
      this.toast.error('Could not clear Qdrant API key', e);
    } finally {
      this.savingVector.set(false);
    }
  }

  protected async verifyVector(): Promise<void> {
    if (this.verifyingVector()) return;
    this.verifyingVector.set(true);
    this.vectorSyncError.set(null);
    try {
      const res = await this.api.verifyVectorConnection();
      this.vectorVerify.set(res);
      const updatedSettings = await this.api.vectorSettings();
      this.applyVectorSettings(updatedSettings);
      await this.status.refresh();
      if (res.connected)
        this.toast.success('Qdrant Cloud verified (read-only)', `${res.collectionCount} collection(s)`);
      else
        this.toast.error(res.errorCategory || 'Qdrant check failed', res.message);
    } catch (e) {
      this.toast.error('Qdrant verification failed', e);
    } finally {
      this.verifyingVector.set(false);
    }
  }

  protected async syncAllVectors(): Promise<void> {
    if (this.syncingVectors()) return;
    this.syncingVectors.set(true);
    this.vectorSyncError.set(null);
    try {
      const res = await this.api.syncAllVectors();
      this.toast.success('All chunks synced to Qdrant', `${res.syncedChunks} synced · ${res.totalPoints} total points`);
      await this.status.refresh();
    } catch (e) {
      this.vectorSyncError.set(errorMessage(e));
      this.toast.error('Qdrant sync failed', e);
    } finally {
      this.syncingVectors.set(false);
    }
  }
}
