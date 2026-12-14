import {
  Component,
  Input,
  Output,
  EventEmitter,
  ViewChild,
  ElementRef,
  NgZone,
  ChangeDetectorRef,
} from '@angular/core';
import { LucideAngularModule } from 'lucide-angular';
import { Layout, Vertex, icons, Point, Note, Wire, context, label, wheelMotion, inferred } from './model';

@Component({
  selector: 'graph-canvas',
  standalone: true,
  imports: [LucideAngularModule],
  templateUrl: 'canvas.html',
  styleUrl: 'canvas.css',
})
export class Canvas {
  @Input({ required: true }) diagram!: Layout;
  @Input({ required: true }) focus!: Vertex;
  @Input() notes = new Map<string, Note>();
  @Input() status = new Map<string, string>();
  @Input() diff = new Map<string, string>();
  @Input() expanded = false;
  @Input() selected?: string;
  @Output() inspect = new EventEmitter<Vertex>();
  @Output() centerNode = new EventEmitter<Vertex>();
  @Output() expand = new EventEmitter<void>();
  @Output() evidence = new EventEmitter<Wire>();
  @ViewChild('stage') stage!: ElementRef<HTMLElement>;
  icons = icons;
  inferred = inferred;
  hovered = '';
  private moved = false;
  zoom = 1;
  fit = 1;
  dx = 0;
  dy = 0;
  width = 0;
  height = 0;
  drag?: Point;
  observer?: ResizeObserver;
  constructor(
    private zone: NgZone,
    private cd: ChangeDetectorRef,
  ) {}
  ngOnChanges(changes: any) {
    if (this.stage && changes.diagram) {
      this.hovered = '';
      if (
        changes.focus?.previousValue?.id !== this.focus.id ||
        changes.expanded ||
        !changes.diagram.previousValue
      )
        this.center();
    }
  }
  ngAfterViewInit() {
    this.observer = new ResizeObserver(() =>
      this.zone.run(() => {
        if (!this.width || !this.moved) this.center();
        else {
          const box = this.stage.nativeElement;
          this.dx += (box.clientWidth - this.width) / 2;
          this.width = box.clientWidth;
          this.height = box.clientHeight;
        }
        this.cd.detectChanges();
      }),
    );
    this.observer.observe(this.stage.nativeElement);
  }
  ngOnDestroy() {
    this.observer?.disconnect();
  }
  get percent() {
    return Math.round(this.zoom * 100);
  }
  get mapScale() {
    return Math.min(142 / this.diagram.width, 82 / this.diagram.height);
  }
  get transform() {
    return 'translate(' + this.dx + 'px,' + this.dy + 'px) scale(' + this.zoom + ')';
  }
  center(fitAll = false) {
    this.moved = false;
    const box = this.stage.nativeElement;
    this.width = box.clientWidth;
    this.height = box.clientHeight;
    this.fit = Math.max(
      0.01,
      Math.min(1.1, (this.width - 54) / this.diagram.width, (this.height - 125) / this.diagram.height),
    );
    const floor = this.expanded ? 0.86 : this.diagram.lanes ? 0.79 : 0.76;
    this.zoom = fitAll ? this.fit : Math.max(floor, this.fit);
    const focus = this.diagram.cards.find((c) => c.v.id === this.focus.id)!;
    const mid = focus.x + (this.diagram.lanes ? 132 : 114);
    const w = this.zoom * this.diagram.width;
    this.dx =
      w <= this.width || fitAll
        ? (this.width - w) / 2
        : Math.min(18, Math.max(this.width - w - 18, this.width / 2 - mid * this.zoom));
    this.dy = Math.max(58, (this.height - 26 - this.zoom * this.diagram.height) / 2);
  }
  scale(amount: number, x = this.width / 2, y = this.height / 2) {
    this.moved = true;
    const z = Math.max(0.08, Math.min(2.25, this.zoom * amount));
    this.dx = x - ((x - this.dx) * z) / this.zoom;
    this.dy = y - ((y - this.dy) * z) / this.zoom;
    this.zoom = z;
  }
  wheel(e: WheelEvent) {
    e.preventDefault();
    const motion = wheelMotion(
      e.deltaX,
      e.deltaY,
      e.deltaMode,
      this.height,
      e.shiftKey,
      e.metaKey || e.ctrlKey,
    );
    if (!e.metaKey && !e.ctrlKey) {
      this.moved = true;
      this.dx -= motion.x;
      this.dy -= motion.y;
      return;
    }
    const bounds = this.stage.nativeElement.getBoundingClientRect();
    this.scale(motion.scale, e.clientX - bounds.left, e.clientY - bounds.top);
  }
  start(e: PointerEvent) {
    if (e.button !== 0 || (e.target as Element).closest('button,.floating')) return;
    this.drag = { x: e.clientX - this.dx, y: e.clientY - this.dy };
    this.stage.nativeElement.setPointerCapture(e.pointerId);
  }
  move(e: PointerEvent) {
    if (this.drag) {
      this.moved = true;
      this.dx = e.clientX - this.drag.x;
      this.dy = e.clientY - this.drag.y;
    }
  }
  navigate(e: MouseEvent) {
    this.moved = true;
    const box = (e.currentTarget as Element).getBoundingClientRect();
    this.dx = this.width / 2 - ((e.clientX - box.left - 7) * this.zoom) / this.mapScale;
    this.dy = this.height / 2 - ((e.clientY - box.top - 7) * this.zoom) / this.mapScale;
  }
  name(v: Vertex) {
    return this.notes.get(v.id)?.label || label(v);
  }
  detail(v: Vertex) {
    return context(v);
  }
  active(w: Wire) {
    const key = this.hovered || this.selected;
    return !!key && key !== this.focus.id && (key === w.edge.from || key === w.edge.to);
  }
}
