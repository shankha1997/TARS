import { TestBed } from '@angular/core/testing';
import { ChatMessageCardComponent } from './chat-message-card.component';

describe('ChatMessageCardComponent', () => {
  it('should create and render user message', () => {
    TestBed.configureTestingModule({ imports: [ChatMessageCardComponent] });
    const fixture = TestBed.createComponent(ChatMessageCardComponent);
    fixture.componentRef.setInput('role', 'user');
    fixture.componentRef.setInput('content', 'How do I create a cluster?');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('How do I create a cluster?');
  });

  it('should render grounded assistant prose, tagged steps, and guardrail note when out of scope', () => {
    TestBed.configureTestingModule({ imports: [ChatMessageCardComponent] });
    const fixture = TestBed.createComponent(ChatMessageCardComponent);
    fixture.componentRef.setInput('role', 'assistant');
    fixture.componentRef.setInput('inScope', true);
    fixture.componentRef.setInput('content', '### Overview\n**Step summary** for `HRMS`:\n- Verified rule');
    fixture.componentRef.setInput('steps', [
      '[Depot Admin] Open Administration menu.',
      '[Depot Admin] Click Department Transfer.',
      '[L1 Manager] Approve request.'
    ]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('h4')?.textContent).toContain('Overview');
    expect(fixture.nativeElement.querySelector('strong')?.textContent).toContain('Step summary');
    expect(fixture.nativeElement.querySelector('code')?.textContent).toContain('HRMS');
    const tags = Array.from(fixture.nativeElement.querySelectorAll('.step-tag') as NodeListOf<Element>).map(e => e.textContent?.trim());
    expect(tags).toEqual(['Depot Admin', 'L1 Manager']);
    expect(fixture.nativeElement.querySelectorAll('.step-card').length).toBe(3);

    fixture.componentRef.setInput('inScope', false);
    fixture.componentRef.setInput('content', 'Not found.');
    fixture.componentRef.setInput('steps', []);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Zero-Hallucination Guardrail');
    expect(fixture.nativeElement.textContent).toContain('Not found.');
  });

  it('should drop a leading step number the badge already shows', () => {
    TestBed.configureTestingModule({ imports: [ChatMessageCardComponent] });
    const fixture = TestBed.createComponent(ChatMessageCardComponent);
    fixture.componentRef.setInput('role', 'assistant');
    fixture.componentRef.setInput('steps', ['1. Log in.', 'Step 2: Open the menu.', '[Admin] 3) Save.', 'Step 8 (L1 Manager): Approve.']);
    fixture.detectChanges();

    const bodies = Array.from(fixture.nativeElement.querySelectorAll('.step-body') as NodeListOf<Element>).map(e => e.textContent?.trim());
    expect(bodies).toEqual(['Log in.', 'Open the menu.', 'Save.', 'Step 8 (L1 Manager): Approve.']);
  });

  it('shows Listen only for a saved, grounded answer when voice is enabled', () => {
    TestBed.configureTestingModule({ imports: [ChatMessageCardComponent] });
    const fixture = TestBed.createComponent(ChatMessageCardComponent);
    const listen = () =>
      Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>).some(b => b.textContent?.includes('Listen'));
    fixture.componentRef.setInput('role', 'assistant');
    fixture.componentRef.setInput('content', 'Grounded answer.');
    fixture.componentRef.setInput('inScope', true);
    fixture.componentRef.setInput('sessionId', 's-1');
    fixture.componentRef.setInput('messageId', 5);
    fixture.detectChanges();
    expect(listen()).toBe(false);

    fixture.componentRef.setInput('voiceEnabled', true);
    fixture.detectChanges();
    expect(listen()).toBe(true);

    fixture.componentRef.setInput('inScope', false);
    fixture.detectChanges();
    expect(listen()).toBe(false);
  });
});
