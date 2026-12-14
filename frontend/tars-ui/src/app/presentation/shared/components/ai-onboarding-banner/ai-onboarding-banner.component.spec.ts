import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AiOnboardingComponent } from './ai-onboarding-banner.component';

describe('AiOnboardingComponent', () => {
  it('should create and display TARS Studio Logo', () => {
    TestBed.configureTestingModule({
      imports: [AiOnboardingComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(AiOnboardingComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    const logo = fixture.nativeElement.querySelector('img[alt="TARS Studio Logo"]');
    expect(logo).toBeTruthy();
  });
});
