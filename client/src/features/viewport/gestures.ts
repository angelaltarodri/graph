import { Directive, ElementRef, EventEmitter, HostListener, Input, Output } from '@angular/core';
import { Point, wheelMotion } from '../../model';

export type Zoom = { amount: number; x?: number; y?: number };

@Directive({
  selector: '[graphGestures]',
  standalone: true,
  host: {
    tabindex: '0',
    '[class.dragging]': 'dragging',
    '[style.touch-action]': '"none"',
  },
})
export class GraphGestures {
  @Input() nativeScroll = false;
  @Output() magnify = new EventEmitter<Zoom>();
  @Output() pan = new EventEmitter<Point>();
  dragging = false;
  private pointers = new Map<number, Point>();
  private gestureScale = 1;
  private element: HTMLElement;
  private events = new AbortController();
  constructor(host: ElementRef<HTMLElement>) {
    this.element = host.nativeElement;
    this.element.addEventListener('wheel', this.wheel, {
      capture: true,
      passive: false,
      signal: this.events.signal,
    });
  }
  ngOnDestroy() {
    this.events.abort();
  }

  private zoomAt(amount: number, clientX: number, clientY: number) {
    const box = this.element.getBoundingClientRect();
    this.magnify.emit({ amount, x: clientX - box.left, y: clientY - box.top });
  }
  private wheel = (e: WheelEvent) => {
    const zoom = e.ctrlKey || e.metaKey;
    if (!zoom && this.nativeScroll && !e.shiftKey) return;
    e.preventDefault();
    const m = wheelMotion(e.deltaX, e.deltaY, e.deltaMode, this.element.clientHeight, e.shiftKey, zoom);
    if (zoom) this.zoomAt(m.scale, e.clientX, e.clientY);
    else this.pan.emit({ x: -m.x, y: -m.y });
  };
  @HostListener('document:keydown', ['$event'])
  key(e: KeyboardEvent) {
    if (
      !(e.ctrlKey || e.metaKey) ||
      e.altKey ||
      e.defaultPrevented ||
      (e.target as Element)?.closest?.('input,textarea,select,[contenteditable]') ||
      document.querySelector('[role=dialog],.modal') ||
      !this.element.matches(':hover,:focus-within')
    )
      return;
    const amount = e.key === '0' ? 0 : e.key === '-' ? 0.85 : ['+', '='].includes(e.key) ? 1 / 0.85 : null;
    if (amount == null) return;
    e.preventDefault();
    this.magnify.emit({ amount });
  }
  @HostListener('gesturestart', ['$event'])
  @HostListener('gesturechange', ['$event'])
  safari(e: Event) {
    const { scale, clientX, clientY } = e as MouseEvent & { scale: number };
    e.preventDefault();
    if (e.type === 'gesturechange' && this.pointers.size < 2)
      this.zoomAt(scale / this.gestureScale, clientX, clientY);
    this.gestureScale = scale;
  }
  @HostListener('pointerdown', ['$event'])
  down(e: PointerEvent) {
    if (e.button !== 0 || (e.target as Element).closest('.floating,.zoom')) return;
    if (e.pointerType !== 'touch' && (e.target as Element).closest('button,a,.hit')) return;
    this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (e.pointerType !== 'touch') this.element.setPointerCapture(e.pointerId);
  }
  @HostListener('pointermove', ['$event'])
  move(e: PointerEvent) {
    const prior = this.pointers.get(e.pointerId);
    if (!prior) return;
    const x = e.clientX,
      y = e.clientY;
    if (!this.dragging && this.pointers.size === 1 && Math.hypot(x - prior.x, y - prior.y) < 3) return;
    this.dragging = true;
    if (!this.element.hasPointerCapture(e.pointerId)) this.element.setPointerCapture(e.pointerId);
    this.pointers.set(e.pointerId, { x, y });
    if (this.pointers.size === 2) {
      const other = [...this.pointers].find(([id]) => id !== e.pointerId)![1];
      const before = Math.hypot(prior.x - other.x, prior.y - other.y);
      const after = Math.hypot(x - other.x, y - other.y);
      if (before && after) this.zoomAt(after / before, (other.x + x) / 2, (other.y + y) / 2);
    } else this.pan.emit({ x: x - prior.x, y: y - prior.y });
  }
  @HostListener('pointerup', ['$event'])
  @HostListener('pointercancel', ['$event'])
  @HostListener('lostpointercapture', ['$event'])
  up(e: PointerEvent) {
    if (e.type === 'lostpointercapture' && e.target !== this.element) return;
    this.pointers.delete(e.pointerId);
    if (!this.pointers.size) this.dragging = false;
  }
}
