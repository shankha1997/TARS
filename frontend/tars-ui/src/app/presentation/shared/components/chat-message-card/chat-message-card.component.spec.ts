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

  it('should render grounded assistant steps and guardrail note when out of scope', () => {
    TestBed.configureTestingModule({ imports: [ChatMessageCardComponent] });
    const fixture = TestBed.createComponent(ChatMessageCardComponent);
    fixture.componentRef.setInput('role', 'assistant');
    fixture.componentRef.setInput('inScope', false);
    fixture.componentRef.setInput('content', 'Not found.');
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Zero-Hallucination Guardrail');
    expect(fixture.nativeElement.textContent).toContain('Not found.');
  });
});
