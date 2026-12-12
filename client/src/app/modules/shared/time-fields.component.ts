import { ChangeDetectionStrategy, ChangeDetectorRef, Component, EventEmitter, Input, Output, forwardRef, inject } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

const HOURS = Array.from({ length: 24 }, (_, i) => String(i).padStart(2, '0'));
const MINUTES = Array.from({ length: 60 }, (_, i) => String(i).padStart(2, '0'));

@Component({
  selector: 'app-time24',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="t24">
      <select class="t24-sel" aria-label="Hora" [disabled]="disabled" (change)="onHour($any($event.target).value)">
        <option value="" [selected]="hour === ''">--</option>
        @for (h of hours; track h) { <option [value]="h" [selected]="h === hour">{{ h }}</option> }
      </select>
      <span class="t24-sep">:</span>
      <select class="t24-sel" aria-label="Minuts" [disabled]="disabled" (change)="onMinute($any($event.target).value)">
        <option value="" [selected]="minute === ''">--</option>
        @for (m of minutes; track m) { <option [value]="m" [selected]="m === minute">{{ m }}</option> }
      </select>
    </div>
  `,
  styles: [`
    :host { display: block; min-width: 0; max-width: 100%; }
    .t24 { display: flex; align-items: center; gap: 6px; min-width: 0; }
    .t24-sel { flex: 1 1 0; min-width: 0; width: 100%; box-sizing: border-box; min-height: 46px; padding: 8px 6px; font-size: 1rem; text-align: center; }
    .t24-sep { font-weight: 700; }
  `],
})
export class Time24Component {
  readonly hours = HOURS;
  readonly minutes = MINUTES;
  hour = '';
  minute = '';
  @Input() disabled = false;
  @Input() set value(raw: string | null | undefined) {
    const match = /^(\d{1,2}):(\d{2})/.exec(String(raw ?? ''));
    this.hour = match ? match[1].padStart(2, '0') : '';
    this.minute = match ? match[2] : '';
  }
  @Output() valueChange = new EventEmitter<string>();

  onHour(hour: string) {
    this.hour = hour;
    this.valueChange.emit(hour ? `${hour}:${this.minute || '00'}` : '');
  }

  onMinute(minute: string) {
    this.minute = minute;
    this.valueChange.emit(minute ? `${this.hour || '00'}:${minute}` : '');
  }
}

const DAYS = Array.from({ length: 31 }, (_, i) => String(i + 1).padStart(2, '0'));
const MONTHS = Array.from({ length: 12 }, (_, i) => String(i + 1).padStart(2, '0'));

@Component({
  selector: 'app-date24',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Date24Component), multi: true }],
  template: `
    <div class="d24">
      <select class="d24-sel" aria-label="Dia" [disabled]="disabled" (change)="onPart('day', $any($event.target).value)">
        <option value="" [selected]="day === ''">dd</option>
        @for (d of days; track d) { <option [value]="d" [selected]="d === day">{{ d }}</option> }
      </select>
      <span class="d24-sep">/</span>
      <select class="d24-sel" aria-label="Mes" [disabled]="disabled" (change)="onPart('month', $any($event.target).value)">
        <option value="" [selected]="month === ''">mm</option>
        @for (m of months; track m) { <option [value]="m" [selected]="m === month">{{ m }}</option> }
      </select>
      <span class="d24-sep">/</span>
      <select class="d24-sel d24-year" aria-label="Any" [disabled]="disabled" (change)="onPart('year', $any($event.target).value)">
        <option value="" [selected]="year === ''">aaaa</option>
        @for (y of years(); track y) { <option [value]="y" [selected]="y === year">{{ y }}</option> }
      </select>
    </div>
  `,
  styles: [`
    :host { display: block; min-width: 0; max-width: 100%; }
    .d24 { display: flex; align-items: center; gap: 4px; min-width: 0; }
    .d24-sel { flex: 1 1 0; min-width: 0; width: 100%; box-sizing: border-box; min-height: 46px; padding: 8px 0; font-size: 1rem; text-align: center; text-align-last: center; -webkit-appearance: none; appearance: none; background-image: none; border: 1px solid #cbd5e1; border-radius: 8px; background-color: #fff; }
    .d24-year { flex-grow: 1.5; }
    .d24-sep { font-weight: 700; }
  `],
})
export class Date24Component implements ControlValueAccessor {
  private readonly cdr = inject(ChangeDetectorRef);
  readonly days = DAYS;
  readonly months = MONTHS;
  day = '';
  month = '';
  year = '';
  @Input() disabled = false;
  @Input() set value(raw: string | null | undefined) { this.parse(raw); }
  @Output() valueChange = new EventEmitter<string>();
  private onChange: (value: string) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  years() {
    const current = new Date().getFullYear();
    const list: number[] = [];
    for (let y = current - 2; y <= current + 5; y++) list.push(y);
    const own = Number(this.year);
    if (own && !list.includes(own)) list.push(own);
    return list.sort((a, b) => a - b).map(String);
  }

  writeValue(raw: string | null): void { this.parse(raw); this.cdr.markForCheck(); }
  registerOnChange(fn: (value: string) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(disabled: boolean): void { this.disabled = disabled; this.cdr.markForCheck(); }

  onPart(part: 'day' | 'month' | 'year', value: string) {
    this[part] = value;
    if (this.day && this.month && this.year) {
      const max = new Date(Number(this.year), Number(this.month), 0).getDate();
      if (Number(this.day) > max) this.day = String(max).padStart(2, '0');
    }
    const out = this.day && this.month && this.year ? `${this.year}-${this.month}-${this.day}` : '';
    this.onChange(out);
    this.onTouched();
    this.valueChange.emit(out);
  }

  private parse(raw: string | null | undefined) {
    const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(raw ?? ''));
    if (match) { this.year = match[1]; this.month = match[2]; this.day = match[3]; }
    else if (!raw) { this.year = ''; this.month = ''; this.day = ''; }
  }
}

@Component({
  selector: 'app-datetime24',
  standalone: true,
  imports: [Time24Component, Date24Component],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="dt24">
      <app-date24 class="dt24-date" [disabled]="disabled" [value]="date" (valueChange)="onDate($event)" />
      <app-time24 [disabled]="disabled" [value]="time" (valueChange)="onTime($event)" />
    </div>
  `,
  styles: [`
    :host { display: block; min-width: 0; max-width: 100%; }
    .dt24 { display: grid; grid-template-columns: minmax(0, 3fr) minmax(0, 2fr); gap: 8px; min-width: 0; }
    .dt24-date { width: 100%; min-width: 0; box-sizing: border-box; min-height: 46px; font-size: 1rem; }
    @media (max-width: 480px) { .dt24 { grid-template-columns: minmax(0, 1fr); } }
  `],
})
export class Datetime24Component {
  date = '';
  time = '';
  @Input() disabled = false;
  @Input() set value(raw: string | null | undefined) {
    const [date = '', time = ''] = String(raw ?? '').split('T');
    this.date = date.slice(0, 10);
    this.time = time.slice(0, 5);
  }
  @Output() valueChange = new EventEmitter<string>();

  onDate(date: string) {
    this.date = date;
    this.emit();
  }

  onTime(time: string) {
    this.time = time;
    this.emit();
  }

  private emit() {
    this.valueChange.emit(this.date ? `${this.date}T${this.time || '00:00'}` : '');
  }
}
