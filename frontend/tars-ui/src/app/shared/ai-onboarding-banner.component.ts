import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { QuotaTier } from '../core/models';
import { SetupStatusService } from '../core/setup-status.service';
import { ToastService } from '../core/toast.service';
import { IconComponent } from './icon.component';

@Component({
  selector: 'app-ai-onboarding',
  imports: [FormsModule, RouterLink, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="onboard-panel fade-in" [class.in-modal]="inModal()">
      <div class="onboard-head">
        <div class="onboard-badge"><app-icon name="sparkles" [size]="18" /></div>
        <div class="grow">
          <div class="onboard-title">Connect Your Gemini API Key</div>
          <p class="small secondary">
            TARS runs live 768-d semantic embeddings, OCR, and grounded Q&amp;A using your encrypted Gemini API key (protected with Windows DPAPI).
          </p>
        </div>
        @if (!inModal()) {
          <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="status.dismissBanner()" aria-label="Dismiss banner">
            <app-icon name="x" [size]="14" />
          </button>
        }
      </div>

      <div class="onboard-controls">
        <div class="field grow">
          <label class="label" for="onb-key">Gemini API Key</label>
          <div class="input-wrap">
            <input id="onb-key" class="input mono" [type]="showKey() ? 'text' : 'password'"
                   [(ngModel)]="apiKey" placeholder="AIza..." autocomplete="off" />
            <button type="button" class="btn btn-ghost btn-icon btn-sm input-action"
                    (click)="showKey.set(!showKey())" [attr.aria-label]="showKey() ? 'Hide API key' : 'Show API key'">
              <app-icon [name]="showKey() ? 'eyeOff' : 'eye'" [size]="14" />
            </button>
          </div>
        </div>

        <div class="field tier-field">
          <label class="label" for="onb-tier">Quota Tier</label>
          <select id="onb-tier" class="select" [(ngModel)]="quotaTier">
            <option value="Free">Free Tier</option>
            <option value="Paid">Paid Tier</option>
            <option value="Custom">Custom</option>
          </select>
        </div>

        <div class="field model-field">
          <label class="label" for="onb-model">Default Model</label>
          <select id="onb-model" class="select" [(ngModel)]="defaultModel">
            <option value="gemini-3.5-flash-lite">Fast · 3.5 Flash-Lite</option>
            <option value="gemini-3.8-flash">Balanced · 3.8 Flash</option>
            <option value="gemini-4-hydrogen">Deep · 4 Hydrogen</option>
            <option value="gemini-4-neon">Precision · 4 Neon</option>
          </select>
        </div>

        <div class="onboard-actions">
          <button type="button" class="btn btn-primary" [disabled]="busy() || !apiKey.trim()" (click)="activate()">
            @if (busy()) { <span class="spinner"></span> } @else { <app-icon name="zap" [size]="14" /> }
            Validate &amp; Activate
          </button>
          <a class="btn btn-secondary" routerLink="/settings" (click)="completed.emit()">
            <app-icon name="sliders" [size]="14" /> Full AI Settings
          </a>
        </div>
      </div>

      @if (resultMsg()) {
        <div class="callout" [class.success]="resultOk()" [class.danger]="!resultOk()" style="margin-top:12px">
          <app-icon [name]="resultOk() ? 'checkCircle' : 'alert'" class="callout-icon" />
          <div>
            <h4>{{ resultOk() ? 'Gemini Connected' : 'Validation Failed' }}</h4>
            <p>{{ resultMsg() }}</p>
          </div>
        </div>
      }
    </section>
  `,
  styles: [`
    .onboard-panel {
      margin: 18px 30px 0;
      padding: 18px 20px;
      background: var(--surface);
      border: 1px solid var(--accent-border);
      border-radius: var(--r-md);
      box-shadow: var(--shadow-card);
    }
    .onboard-panel.in-modal { margin: 0; border: 0; padding: 0; box-shadow: none; background: transparent; }
    .onboard-head { display: flex; align-items: flex-start; gap: 12px; margin-bottom: 14px; }
    .onboard-badge {
      width: 38px; height: 38px; border-radius: 10px; flex: none;
      display: grid; place-items: center;
      background: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent);
    }
    .onboard-title { font-family: var(--font-display); font-size: 15.5px; font-weight: 700; color: var(--ink); }
    .onboard-controls { display: flex; align-items: flex-end; gap: 10px; flex-wrap: wrap; }
    .tier-field { width: 136px; flex: none; }
    .model-field { width: 198px; flex: none; }
    .onboard-actions { display: flex; gap: 8px; flex-wrap: wrap; }
    @media (max-width: 900px) {
      .onboard-panel { margin: 14px 16px 0; padding: 14px; }
      .tier-field, .model-field { width: 100%; }
    }
  `]
})
export class AiOnboardingComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly status = inject(SetupStatusService);

  readonly inModal = input(false);
  readonly completed = output<void>();

  protected apiKey = '';
  protected quotaTier: QuotaTier = 'Free';
  protected defaultModel = 'gemini-3.8-flash';
  protected readonly showKey = signal(false);
  protected readonly busy = signal(false);
  protected readonly resultOk = signal(false);
  protected readonly resultMsg = signal<string | null>(null);

  protected async activate(): Promise<void> {
    const key = this.apiKey.trim();
    if (!key || this.busy()) return;
    this.busy.set(true);
    this.resultMsg.set(null);
    try {
      const check = await this.api.validateAiKey(key);
      if (!check.valid) {
        this.resultOk.set(false);
        this.resultMsg.set(check.message);
        return;
      }
      await this.api.saveAiSettings({
        apiKey: key,
        quotaTier: this.quotaTier,
        defaultModel: this.defaultModel
      });
      await this.api.validateAiKey(null);
      await this.status.refresh();
      this.resultOk.set(true);
      this.resultMsg.set(check.message);
      this.toast.success('Gemini API activated', check.message);
      this.apiKey = '';
      this.completed.emit();
    } catch (e) {
      this.resultOk.set(false);
      this.resultMsg.set(e instanceof Error ? e.message : 'Activation failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
