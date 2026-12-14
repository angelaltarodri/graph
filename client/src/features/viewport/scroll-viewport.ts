import { Component, ViewChild, ElementRef, Input, ChangeDetectorRef } from '@angular/core';
import type { Camera } from '../navigation/view-link';
import { GraphGestures, Zoom } from './gestures';
import { ZoomControls } from './zoom-controls';

// Native scrolling keeps focus, find and keyboard navigation working on tall flows.
// An unscaled wrapper reserves the actual space occupied by the scaled content.
@Component({
  selector: 'graph-viewport',
  standalone: true,
  imports: [GraphGestures, ZoomControls],
  host: { '[class.embedded]': 'embedded' },
  template: ` <div
      class="viewport"
      (scroll)="onScroll()"
      #frame
      graphGestures
      [nativeScroll]="true"
      [attr.aria-label]="name"
      (magnify)="scale($event)"
      (pan)="frame.scrollBy(-$event.x, -$event.y)"
    >
      <div #bounds class="bounds">
        <div #paper class="sheet"><ng-content /></div>
      </div>
    </div>
    <graph-zoom [percent]="percent" (change)="scale({ amount: $event })" (fit)="fit()" />`,
  styles: [
    `
      :host {
        min-height: 0;
        min-width: 0;
        display: flex;
        position: relative;
        flex-direction: column;
        flex: 1;
      }
      .viewport {
        min-height: 0;
        overflow: auto;
        scrollbar-width: thin;
        cursor: grab;
        flex: 1;
        overflow-anchor: none;
        user-select: none;
        overscroll-behavior: contain;
        background:
          radial-gradient(#d8e2ec 0.85px, transparent 1px) center/20px 20px,
          #f7f9fc;
      }
      .viewport.dragging {
        cursor: grabbing;
      }
      .bounds {
        margin: auto;
        overflow: clip;
        position: relative;
      }
      .sheet {
        transform-origin: 0 0;
        width: max-content;
      }
      graph-zoom {
        position: absolute;
        left: 12px;
        bottom: 12px;
      }
      @media (max-width: 600px) {
        graph-zoom {
          position: static;
          align-self: flex-start;
          margin: 3px 10px;
        }
      }
      :host.embedded .viewport {
        overscroll-behavior: auto;
        flex: auto;
        max-height: 62vh;
        border-radius: 14px;
      }
      :host.embedded .sheet {
        width: 100%;
      }
      :host.embedded graph-zoom {
        position: static;
        align-self: flex-end;
        margin-top: 6px;
      }
    `,
  ],
})
export class ScrollViewport {
  @Input() name = 'Diagram';
  @Input() embedded = false;
  @ViewChild('frame') frame!: ElementRef<HTMLElement>;
  @ViewChild('paper') paper!: ElementRef<HTMLElement>;
  @ViewChild('bounds') bounds!: ElementRef<HTMLElement>;
  zoom = 1;
  onScroll() {
    this.cd.markForCheck();
  }
  position(): Camera {
    const el = this.frame.nativeElement;
    return { width: el.clientWidth, zoom: this.zoom, x: el.scrollLeft, y: el.scrollTop };
  }
  restore(state: Partial<Camera>) {
    if (state.zoom) this.scale({ amount: state.zoom / this.zoom });
    this.size();
    if (state.x != null && state.y != null) this.frame.nativeElement.scrollTo(state.x, state.y);
    if (state.width && this.frame.nativeElement.clientWidth !== state.width) this.revealSelection();
  }
  private revealSelection() {
    if (this.embedded) return;
    const el = this.frame.nativeElement.querySelector<HTMLElement>('[data-step][aria-pressed="true"]');
    if (el) this.reveal(Number(el.dataset['step']));
  }
  private observer?: ResizeObserver;
  constructor(private cd: ChangeDetectorRef) {}
  get percent() {
    return Math.round(this.zoom * 100);
  }
  ngAfterViewInit() {
    const frame = this.frame.nativeElement;
    let width = frame.clientWidth;
    this.observer = new ResizeObserver(() => {
      this.size();
      if (width && width !== frame.clientWidth) this.revealSelection();
      width = frame.clientWidth;
    });
    this.observer.observe(frame);
    this.observer.observe(this.paper.nativeElement);
    this.size();
    if (!this.embedded) frame.scrollLeft = frame.clientWidth / 2;
  }
  ngOnDestroy() {
    this.observer?.disconnect();
  }
  private size() {
    const bounds = this.bounds.nativeElement,
      paper = this.paper.nativeElement;
    if (this.embedded) paper.style.width = this.frame.nativeElement.clientWidth + 'px';
    const width = this.frame.nativeElement.clientWidth;
    const scaled = this.zoom * paper.offsetWidth;
    // Leave room for horizontal panning and cursor-anchored zoom even when
    // the whole diagram is narrower than the panel.
    const gutter = this.embedded ? 0 : (width + Math.max(0, width - scaled)) / 2;
    paper.style.marginLeft = gutter + 'px';
    bounds.style.width = Math.ceil(scaled + 2 * gutter) + 'px';
    bounds.style.height = Math.ceil(this.zoom * paper.offsetHeight + (this.embedded ? 0 : 56)) + 'px';
    paper.style.transform = 'scale(' + this.zoom + ')';
  }
  scale({ amount, x, y }: Zoom) {
    const frame = this.frame.nativeElement,
      paper = this.paper.nativeElement;
    const a = paper.getBoundingClientRect(),
      b = frame.getBoundingClientRect();
    const px = (x ?? frame.clientWidth / 2) + b.left,
      py = (y ?? frame.clientHeight / 2) + b.top;
    const u = (px - a.left) / this.zoom,
      v = (py - a.top) / this.zoom;
    this.zoom = amount ? Math.min(3, Math.max(Math.min(0.05, this.zoom), amount * this.zoom)) : 1;
    this.size();
    const after = paper.getBoundingClientRect();
    frame.scrollBy(after.left + u * this.zoom - px, after.top + v * this.zoom - py);
    this.cd.markForCheck();
  }
  fit() {
    const frame = this.frame.nativeElement,
      paper = this.paper.nativeElement;
    this.zoom = Math.min(
      1,
      frame.clientWidth / paper.offsetWidth,
      (this.embedded ? window.innerHeight * 0.62 : Math.max(1, frame.clientHeight - 56)) / paper.offsetHeight,
    );
    this.size();
    frame.scrollTo((frame.scrollWidth - frame.clientWidth) / 2, 0);
  }
  reveal(id: number, center = true) {
    const frame = this.frame.nativeElement;
    const el = frame.querySelector<HTMLElement>('[data-step="' + id + '"]');
    if (!el) return;
    const a = el.getBoundingClientRect(),
      b = frame.getBoundingClientRect();
    // Keep both sides visible when there is space. A jump near an edge
    // should not pan other branches off screen to center a single card.
    const paper = this.paper.nativeElement.getBoundingClientRect();
    const horizontal =
      paper.width <= b.width
        ? paper.left + paper.width / 2
        : Math.max(paper.left + b.width / 2, Math.min(a.left + a.width / 2, paper.right - b.width / 2));
    frame.scrollBy(
      horizontal - b.left - b.width / 2,
      center ? a.top + a.height / 2 - b.top - (b.height - 48) / 2 : 0,
    );
  }
}
