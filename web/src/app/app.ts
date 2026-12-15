import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { WakeNoticeComponent } from './core/wake';

@Component({
  selector: 'sr-root',
  imports: [RouterOutlet, WakeNoticeComponent],
  template: '<router-outlet /><sr-wake-notice />',
})
export class App {}
