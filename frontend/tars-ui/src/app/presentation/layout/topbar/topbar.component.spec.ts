import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PageService } from '../../../core/services/page.service';
import { TopbarComponent } from './topbar.component';

describe('TopbarComponent', () => {
  it('should create and display page header title', () => {
    TestBed.configureTestingModule({
      imports: [TopbarComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const page = TestBed.inject(PageService);
    page.set({ section: 'Workspace', title: 'Command Center' });

    const fixture = TestBed.createComponent(TopbarComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Command Center');
  });
});
