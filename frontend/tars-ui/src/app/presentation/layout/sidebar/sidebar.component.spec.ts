import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SidebarComponent } from './sidebar.component';

describe('SidebarComponent', () => {
  it('should create and render brand logo and navigation links', () => {
    TestBed.configureTestingModule({
      imports: [SidebarComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(SidebarComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    const logo = fixture.nativeElement.querySelector('img[alt="TARS Studio Logo"]');
    expect(logo).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Command Center');
  });
});
