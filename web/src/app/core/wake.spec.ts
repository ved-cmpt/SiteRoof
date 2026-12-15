import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SLOW_REQUEST_MS, WakeState, wakeInterceptor } from './wake';

describe('wakeInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let state: WakeState;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([wakeInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    state = TestBed.inject(WakeState);
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
  });

  it('shows the notice only while an API call is slow', () => {
    http.get('/api/overview').subscribe();
    vi.advanceTimersByTime(SLOW_REQUEST_MS - 1);
    expect(state.waking()).toBe(false);

    vi.advanceTimersByTime(1);
    expect(state.waking()).toBe(true);

    backend.expectOne('/api/overview').flush({});
    expect(state.waking()).toBe(false);
  });

  it('ignores fast calls and calls outside the API', () => {
    http.get('/api/overview').subscribe();
    backend.expectOne('/api/overview').flush({});
    http.get('/assets/logo.svg').subscribe();
    vi.advanceTimersByTime(SLOW_REQUEST_MS * 4);
    expect(state.waking()).toBe(false);
    backend.expectOne('/assets/logo.svg').flush('');
  });

  it('clears the notice when a slow call fails', () => {
    http.get('/api/overview').subscribe({ error: () => undefined });
    vi.advanceTimersByTime(SLOW_REQUEST_MS);
    expect(state.waking()).toBe(true);
    backend.expectOne('/api/overview').flush({ code: 'unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    expect(state.waking()).toBe(false);
  });
});
