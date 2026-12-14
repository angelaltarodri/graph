import { Component, Input, Output, EventEmitter } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule } from 'lucide-angular';
import { Field, Scenario, Tab, numberPattern } from './scenario';

@Component({
  selector: 'graph-scenario',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  templateUrl: 'scenario-panel.html',
  styleUrl: 'scenario-panel.css',
})
export class ScenarioPanel {
  @Input({ required: true }) trial!: Scenario;
  @Input() tab: Tab = 'inputs';
  @Input() active?: number;
  @Input() warning = '';
  @Output() tabChange = new EventEmitter<Tab>();
  @Output() jump = new EventEmitter<number>();
  @Output() inspect = new EventEmitter<number>();
  @Output() changeValues = new EventEmitter<void>();
  @Output() forget = new EventEmitter<void>();
  group = '';
  filter = '';
  showForget = false;
  numberPattern = numberPattern;
  get inputs() {
    return [...this.trial.fields.values()].filter((f) => !f.state);
  }
  get assumptions() {
    return [...this.trial.fields.values()].filter((f) => f.state);
  }
  get fields() {
    return (this.tab === 'inputs' ? this.inputs : this.assumptions)
      .sort((a, b) => Number(b.sites.has(this.active!)) - Number(a.sites.has(this.active!)))
      .filter((f) =>
        this.match(
          f.path +
            ' ' +
            f.label +
            ' ' +
            this.trial.decisions
              .filter((s) => f.sites.has(s.id))
              .map((s) => 'L' + s.line)
              .join(' '),
        ),
      );
  }
  get checks() {
    const steps = this.group === 'Excluded' ? this.trial.flow.steps : this.trial.decisions;
    return steps
      .filter((s) => {
        const status = this.trial.status(s.id);
        return (
          !this.group ||
          this.group === status ||
          (this.group === 'Resolved' && ['Yes', 'No'].includes(status))
        );
      })
      .filter((s) => this.match('L' + s.line + ' ' + s.label + ' ' + this.trial.status(s.id)));
  }
  match(text: string) {
    return text.toLowerCase().includes(this.filter.toLowerCase().trim());
  }
  choose(tab: Tab, group = '') {
    this.group = group;
    this.filter = '';
    this.tabChange.emit(tab);
  }
  value(f: Field) {
    return this.trial.values.get(f.id) ?? (this.trial.implicit(f) ? 'present' : '');
  }
  set(f: Field, raw: string) {
    this.trial.set(f, raw);
    this.changeValues.emit();
  }
  clear() {
    this.trial.values.clear();
    this.trial.run();
    this.changeValues.emit();
    this.filter = '';
  }
}
