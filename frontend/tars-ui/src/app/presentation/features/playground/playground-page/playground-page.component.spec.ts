import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlaygroundPageComponent } from './playground-page.component';

describe('PlaygroundPageComponent', () => {
  it('should create playground controls', () => {
    TestBed.configureTestingModule({
      imports: [PlaygroundPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(PlaygroundPageComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.querySelector('#pg-project')).toBeTruthy();
  });
});
