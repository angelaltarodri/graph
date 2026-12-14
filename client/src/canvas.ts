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
import { Layout, Vertex, icons, Point, Note, Wire } from './model';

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
  @Output() inspect = new EventEmitter<Vertex>();
  @Output() centerNode = new EventEmitter<Vertex>();
  @Output() expand = new EventEmitter<void>();
  @Output() evidence = new EventEmitter<Wire>();
  @ViewChild('stage') stage!: ElementRef<HTMLElement>;
  icons = icons;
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
    if (this.stage && changes.diagram) this.center();
  }
  ngAfterViewInit() {
    this.observer = new ResizeObserver(() =>
      this.zone.run(() => {
        this.center();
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
  center() {
    const box = this.stage.nativeElement;
    this.width = box.clientWidth;
    this.height = box.clientHeight;
    this.fit = Math.max(
      0.12,
      Math.min(1.1, (this.width - 54) / this.diagram.width, (this.height - 125) / this.diagram.height),
    );
    this.zoom = this.fit;
    this.dx = (this.width - this.zoom * this.diagram.width) / 2;
    this.dy = (this.height - 38 - this.zoom * this.diagram.height) / 2;
  }
  scale(amount: number, x = this.width / 2, y = this.height / 2) {
    const z = Math.max(0.08, Math.min(2.25, this.zoom * amount));
    this.dx = x - ((x - this.dx) * z) / this.zoom;
    this.dy = y - ((y - this.dy) * z) / this.zoom;
    this.zoom = z;
  }
  wheel(e: WheelEvent) {
    e.preventDefault();
    const bounds = this.stage.nativeElement.getBoundingClientRect();
    this.scale(
      Math.exp(Math.max(-0.2, Math.min(0.2, -e.deltaY * 0.002))),
      e.clientX - bounds.left,
      e.clientY - bounds.top,
    );
  }
  start(e: PointerEvent) {
    if (e.button !== 0 || (e.target as Element).closest('button,.floating')) return;
    this.drag = { x: e.clientX - this.dx, y: e.clientY - this.dy };
    this.stage.nativeElement.setPointerCapture(e.pointerId);
  }
  move(e: PointerEvent) {
    if (this.drag) {
      this.dx = e.clientX - this.drag.x;
      this.dy = e.clientY - this.drag.y;
    }
  }
  navigate(e: MouseEvent) {
    const box = (e.currentTarget as Element).getBoundingClientRect();
    this.dx = this.width / 2 - ((e.clientX - box.left - 7) * this.zoom) / this.mapScale;
    this.dy = this.height / 2 - ((e.clientY - box.top - 7) * this.zoom) / this.mapScale;
  }
  name(v: Vertex) {
    return this.notes.get(v.id)?.label || v.scenario || v.name;
  }
  detail(v: Vertex) {
    return ['test', 'method', 'type'].includes(v.kind) ? v.path.split('/').pop() : v.detail;
  }
}
