import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlaygroundPageComponent } from './playground-page.component';

describe('PlaygroundPageComponent', () => {
  it('should create redesigned playground header, scope controls, and session drawer trigger', () => {
    TestBed.configureTestingModule({
      imports: [PlaygroundPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(PlaygroundPageComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance).toBeTruthy();
    expect(el.querySelector('#pg-project')).toBeTruthy();
    expect(el.querySelector('#pg-doc')).toBeTruthy();
    expect(el.textContent).toContain('History');
    expect(el.textContent).toContain('New Chat');
  });
});
