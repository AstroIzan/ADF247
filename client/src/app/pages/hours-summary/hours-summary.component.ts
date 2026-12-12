import { Component, ElementRef, NgZone, OnDestroy, OnInit, ViewChild, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import * as L from 'leaflet';
import { Router } from '@angular/router';
import { AuthService } from '../../services/auth.service';
import { DataService, Intervencio, TypeIncendi, UserHoursDetail, UserHoursSummaryRow } from '../../services/data.service';
import { CampaignFormsComponent } from '../../modules/campaign-forms/campaign-forms.component';
import { IntervencionsModalComponent } from '../../modules/intervencions/intervencions-modal.component';

@Component({
  selector: 'app-hours-summary',
  standalone: true,
  imports: [CommonModule, IntervencionsModalComponent, CampaignFormsComponent],
  templateUrl: './hours-summary.component.html',
  styleUrl: './hours-summary.component.css',
})
export class HoursSummaryComponent implements OnInit, OnDestroy {
  ngOnDestroy(): void {
    this.map?.remove();
    this.map = null;
  }
  activeTab = signal<'hores' | 'intervencions' | 'formularis'>('hores');
  intervencions = signal<Intervencio[]>([]);
  intervencionsLoading = signal(false);
  intervencionsError = signal('');
  intervencioTypes = signal<TypeIncendi[]>([]);
  viewIntervencio = signal<Intervencio | null>(null);
  editIntervencio = signal<Intervencio | null>(null);

  loadIntervencions() {
    this.intervencionsLoading.set(true);
    this.intervencionsError.set('');
    this.dataService.getIntervencions({}).subscribe({
      next: (items) => { this.intervencions.set(items); this.intervencionsLoading.set(false); setTimeout(() => this.renderMarkers(true)); },
      error: (error) => {
        this.intervencionsLoading.set(false);
        this.intervencionsError.set(error.error?.message || 'No s’han pogut carregar les intervencions.');
      },
    });
    this.dataService.getIntervencionsContext({}).subscribe({
      next: (ctx) => { this.intervencioTypes.set(ctx.types); this.renderMarkers(); },
      error: () => undefined,
    });
  }

  intervencioType(item: Intervencio) {
    return this.intervencioTypes().find((type) => type.id === item.typeIncendiId)?.name ?? '—';
  }

  hasBomberFirst(item: Intervencio) {
    return item.bombersAttended && item.bombers.some((entry) => entry.firstIntervention);
  }

  intervencioDuration(item: Intervencio) {
    const toMinutes = (value: string | null) => {
      const [h, m] = String(value ?? '').split(':').map(Number);
      return Number.isFinite(h) && Number.isFinite(m) ? h * 60 + m : null;
    };
    const start = toMinutes(item.startTime ?? item.noticeTime);
    const end = toMinutes(item.endTime);
    if (start === null || end === null) return '';
    const diff = (end - start + 1440) % 1440;
    return diff >= 60 ? `${Math.floor(diff / 60)} h ${diff % 60} min` : `${diff} min`;
  }

  private map: L.Map | null = null;
  private markerLayer: L.LayerGroup | null = null;

  @ViewChild('ivMap') set ivMapHost(ref: ElementRef<HTMLDivElement> | undefined) {
    if (!ref) {
      this.map?.remove();
      this.map = null;
      this.markerLayer = null;
      return;
    }
    if (this.map) return;
    this.map = L.map(ref.nativeElement).setView([41.7, 1.8], 8);
    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; OpenStreetMap',
    }).addTo(this.map);
    this.markerLayer = L.layerGroup().addTo(this.map);
    setTimeout(() => { this.map?.invalidateSize(); this.renderMarkers(true); }, 100);
  }

  mappedCount = computed(() => this.intervencions().filter((i) => i.latitude != null && i.longitude != null).length);

  private escapeHtml(value: string) {
    return value.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c] as string));
  }

  renderMarkers(fit = false) {
    if (!this.map || !this.markerLayer) return;
    this.markerLayer.clearLayers();
    const points: L.LatLngTuple[] = [];
    for (const item of this.intervencions()) {
      if (item.latitude == null || item.longitude == null) continue;
      const point: L.LatLngTuple = [item.latitude, item.longitude];
      points.push(point);
      const date = new Date(item.date);
      const day = Number.isNaN(date.getTime()) ? item.date : date.toLocaleDateString('ca-ES', { day: '2-digit', month: '2-digit', year: 'numeric' });
      const time = item.startTime || item.noticeTime || '--:--';
      const popup = document.createElement('div');
      popup.className = 'iv-pop';
      popup.innerHTML =
        `<strong>${this.escapeHtml(item.municipality || 'Sense ubicació')}</strong>` +
        `<span>${this.escapeHtml(this.intervencioType(item))}</span>` +
        `<span>${this.escapeHtml(day)} · ${this.escapeHtml(time)}</span>`;
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'iv-pop-btn';
      button.textContent = 'Més info';
      button.addEventListener('click', () => {
        this.map?.closePopup();
        this.zone.run(() => this.viewIntervencio.set(item));
      });
      popup.appendChild(button);
      L.circleMarker(point, { radius: 10, color: '#b42318', fillColor: '#ef4444', fillOpacity: 0.85, weight: 2 })
        .bindPopup(popup, { minWidth: 160 })
        .addTo(this.markerLayer);
    }
    if (fit && points.length) {
      if (points.length === 1) this.map.setView(points[0], 13);
      else this.map.fitBounds(L.latLngBounds(points), { padding: [30, 30], maxZoom: 14 });
    }
  }

  closeIntervencioEdit() {
    this.editIntervencio.set(null);
    this.loadIntervencions();
  }

  detailUser = signal<UserHoursSummaryRow | null>(null);
  detail = signal<UserHoursDetail | null>(null);
  detailLoading = signal(false);
  detailError = signal('');

  openDetail(row: UserHoursSummaryRow) {
    this.detailUser.set(row);
    this.detail.set(null);
    this.detailError.set('');
    this.detailLoading.set(true);
    this.dataService.getUserHoursDetail(row.userId).subscribe({
      next: (detail) => {
        this.detail.set(detail);
        this.detailLoading.set(false);
      },
      error: (error) => {
        this.detailLoading.set(false);
        this.detailError.set(error.error?.message || error.message || 'No s’ha pogut carregar el detall.');
      },
    });
  }

  closeDetail() {
    this.detailUser.set(null);
  }

  detailStatus(item: UserHoursDetail['items'][number]) {
    if (!item.answered) return { label: 'No respost', css: 'status-warn' };
    if (!item.response) return { label: 'Resposta NO', css: 'status-muted' };
    if (item.attended) return { label: 'Ha assistit', css: 'status-ok' };
    return item.justified
      ? { label: 'No assisteix · justificat', css: 'status-warn' }
      : { label: 'No assisteix · sense justificar', css: 'status-bad' };
  }

  loading = signal(false);
  error = signal('');
  generatedAt = signal<string | null>(null);
  isConfigured = signal(true);
  rows = signal<UserHoursSummaryRow[]>([]);
  totalHours = computed(() => this.rows().reduce((total, row) => total + this.formatRoundedHours(row.totalHours), 0));
  totalPenalties = computed(() => this.rows().reduce(
    (total, row) => total + this.formatRoundedHours(row.unansweredPenaltyHours) + this.formatRoundedHours(row.noShowPenaltyHours),
    0,
  ));
  totalUnanswered = computed(() => this.rows().reduce((total, row) => total + (Number(row.unansweredCount) || 0), 0));

  private zone = inject(NgZone);

  constructor(
    private authService: AuthService,
    private dataService: DataService,
    private router: Router,
  ) {}

  ngOnInit(): void {
    if (!this.authService.isLoggedIn()) {
      this.router.navigate(['/login']);
      return;
    }

    if (!this.authService.isManager()) {
      this.router.navigate(['/home']);
      return;
    }

    this.loadSummary();
    this.loadIntervencions();
  }

  loadSummary() {
    this.loading.set(true);
    this.error.set('');

    this.dataService.getHoursSummary().subscribe({
      next: (summary) => {
        this.rows.set(Array.isArray(summary?.users) ? summary.users : []);
        this.generatedAt.set(summary?.generatedAt || null);
        this.isConfigured.set(summary?.isConfigured !== false);
        this.loading.set(false);
      },
      error: (err) => {
        this.rows.set([]);
        this.generatedAt.set(null);
        this.isConfigured.set(true);
        this.error.set(err.message || 'No s\'ha pogut carregar el resum d\'hores.');
        this.loading.set(false);
      },
    });
  }

  formatRoundedHours(value: number | null | undefined) {
    const parsed = Number(value);
    if (!Number.isFinite(parsed)) {
      return 0;
    }

    return Math.round(parsed);
  }
}
