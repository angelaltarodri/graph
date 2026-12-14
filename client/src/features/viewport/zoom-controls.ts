import { Component, Input, Output, EventEmitter } from '@angular/core';
import { LucideAngularModule } from 'lucide-angular';

@Component({
  selector: 'graph-zoom',
  standalone: true,
  imports: [LucideAngularModule],
  template: ` <div class="zoom" role="group" aria-label="Diagram zoom">
    <button title="Zoom out" (click)="change.emit(0.85)"><lucide-icon name="minus" [size]="16" /></button>
    <button title="Actual size" class="pct" (click)="change.emit(0)">{{ percent }}%</button>
    <button title="Zoom in" (click)="change.emit(1 / 0.85)"><lucide-icon name="plus" [size]="16" /></button>
    <i></i>
    <button title="Fit to view" (click)="fit.emit()"><lucide-icon name="scan" [size]="16" /></button>
  </div>`,
  styles: [
    `
      :host {
        display: inline-flex;
        z-index: 2;
      }
      .zoom {
        display: flex;
        align-items: center;
        background: white;
        padding: 3px;
        border: 1px solid var(--border);
        border-radius: 9px;
        box-shadow: 0 2px 7px #19304b0a;
        color: #40586e;
      }
      button {
        width: 30px;
        height: 28px;
        justify-content: center;
      }
      .pct {
        width: 50px;
        font-size: 12px;
        font-variant-numeric: tabular-nums;
      }
      i {
        width: 1px;
        height: 17px;
        background: var(--border);
        margin: 0 4px;
      }
      @media (max-width: 440px) {
        button {
          width: 26px;
        }
        .pct {
          width: 42px;
        }
      }
    `,
  ],
})
export class ZoomControls {
  @Input() percent = 100;
  @Output() change = new EventEmitter<number>();
  @Output() fit = new EventEmitter<void>();
}
