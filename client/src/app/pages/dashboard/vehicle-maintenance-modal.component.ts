import { Date24Component } from '../../modules/shared/time-fields.component';
import { Component, EventEmitter, Input, OnInit, Output, signal } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../services/auth.service';
import { DataService, VehicleMaintenanceDetail } from '../../services/data.service';

@Component({
  selector: 'app-vehicle-maintenance-modal',
  standalone: true,
  imports: [Date24Component, CommonModule, FormsModule, DatePipe],
  templateUrl: './vehicle-maintenance-modal.component.html',
  styleUrl: './vehicle-maintenance-modal.component.css',
})
export class VehicleMaintenanceModalComponent implements OnInit {
  @Input({ required: true }) vehicleId!: number;
  @Output() closed = new EventEmitter<void>();

  detail = signal<VehicleMaintenanceDetail | null>(null);
  error = signal('');
  busy = signal(false);
  itvInput = '';
  kmsInput: number | null = null;
  editingKms = false;
  newNote = '';
  myCarnet: string | null = null;

  constructor(private dataService: DataService, private authService: AuthService) {
    this.myCarnet = this.authService.getCachedNCarnet();
  }

  ngOnInit() { this.load(); }

  load() {
    this.dataService.getMaintenanceDetail(this.vehicleId).subscribe({
      next: (detail) => {
        this.detail.set(detail);
        this.itvInput = detail.itvDate ?? '';
        this.kmsInput = detail.kms;
      },
      error: (e) => this.error.set(e.error?.message || 'No s’ha pogut carregar el vehicle.'),
    });
  }

  itvState(): 'none' | 'expired' | 'soon' | 'ok' {
    const itv = this.detail()?.itvDate;
    if (!itv) return 'none';
    const days = (new Date(itv + 'T00:00:00').getTime() - Date.now()) / 86400000;
    return days < 0 ? 'expired' : days <= 30 ? 'soon' : 'ok';
  }

  saveItv() { this.run(this.dataService.setVehicleItv(this.vehicleId, this.itvInput || null)); }

  saveKms() {
    if (this.kmsInput === null || this.kmsInput < 0) { this.error.set('Indica uns km vàlids.'); return; }
    this.run(this.dataService.setVehicleKms(this.vehicleId, Number(this.kmsInput)), () => (this.editingKms = false));
  }

  addNote() {
    const text = this.newNote.trim();
    if (!text) return;
    this.run(this.dataService.addVehicleNote(this.vehicleId, text), () => (this.newNote = ''));
  }

  toggle(noteId: number, completed: boolean) { this.run(this.dataService.completeVehicleNote(noteId, completed)); }

  remove(noteId: number) {
    if (!confirm('Vols eliminar aquesta nota?')) return;
    this.run(this.dataService.deleteVehicleNote(noteId));
  }

  private run(request: import('rxjs').Observable<unknown>, after?: () => void) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    request.subscribe({
      next: () => { after?.(); this.busy.set(false); this.load(); },
      error: (e) => { this.error.set(e.error?.message || 'No s’ha pogut desar.'); this.busy.set(false); },
    });
  }
}
