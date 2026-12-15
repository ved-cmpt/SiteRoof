import { HttpInterceptorFn } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, Injectable, computed, inject, signal } from '@angular/core';
import { defer, finalize } from 'rxjs';

/** An API call slower than this shows the "waking up" notice. A resumed database answers well within it. */
export const SLOW_REQUEST_MS = 2500;

/**
 * Counts API calls that are taking unusually long. On the free hosting tier the database pauses when idle and
 * the first request afterwards waits while it resumes (up to about a minute); the UI says so instead of looking stuck.
 */
@Injectable({ providedIn: 'root' })
export class WakeState {
  private readonly slow = signal(0);
  readonly waking = computed(() => this.slow() > 0);

  started(): void {
    this.slow.update((n) => n + 1);
  }

  finished(): void {
    this.slow.update((n) => Math.max(0, n - 1));
  }
}

export const wakeInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith('/api/')) return next(req);
  const state = inject(WakeState);
  return defer(() => {
    let flagged = false;
    const timer = setTimeout(() => {
      flagged = true;
      state.started();
    }, SLOW_REQUEST_MS);
    return next(req).pipe(
      finalize(() => {
        clearTimeout(timer);
        if (flagged) state.finished();
      }),
    );
  });
};

@Component({
  selector: 'sr-wake-notice',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="wake" role="status" aria-live="polite">
      @if (state.waking()) {
        <div class="card" data-testid="wake-notice">
          <span class="spinner" aria-hidden="true"></span>
          <div>
            <strong>Waking up the database, one moment…</strong>
            <span class="sub">It pauses when nobody is using the demo. The first request can take up to a minute.</span>
          </div>
        </div>
      }
    </div>
  `,
  styles: `
    .wake { position: fixed; z-index: 1100; left: 50%; bottom: var(--sr-s5); transform: translateX(-50%); width: min(440px, calc(100vw - 32px)); pointer-events: none; }
    .card { display: flex; gap: var(--sr-s3); align-items: flex-start; padding: var(--sr-s3) var(--sr-s4); background: var(--sr-surface); color: var(--sr-ink); border: 1px solid var(--sr-line-strong); border-radius: var(--sr-radius); box-shadow: var(--sr-shadow); font-size: var(--sr-app-small); line-height: 1.45; pointer-events: auto; }
    strong { display: block; font-weight: 600; }
    .sub { display: block; color: var(--sr-ink-3); }
    .spinner { flex: none; width: 16px; height: 16px; margin-top: 2px; border-radius: 50%; border: 2px solid var(--sr-line-strong); border-top-color: var(--sr-accent); animation: spin 0.9s linear infinite; }
    @keyframes spin { to { transform: rotate(360deg); } }
    @media (prefers-reduced-motion: reduce) { .spinner { animation: none; border-top-color: var(--sr-line-strong); } }
  `,
})
export class WakeNoticeComponent {
  protected readonly state = inject(WakeState);
}
