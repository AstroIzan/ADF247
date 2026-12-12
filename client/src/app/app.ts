import { Component, HostListener, ViewChild, effect } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterLink, RouterLinkActive, RouterOutlet, NavigationEnd } from '@angular/router';
import { filter } from 'rxjs';
import { AuthService } from './services/auth.service';
import { PushNotificationsService } from './services/push-notifications.service';
import { ProfileComponent } from './pages/profile/profile.component';
import { SettingsComponent } from './pages/settings/settings.component';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive, ProfileComponent, SettingsComponent],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  @ViewChild(ProfileComponent) profileComponent?: ProfileComponent;
  @ViewChild(SettingsComponent) settingsComponent?: SettingsComponent;
  currentPath = '';
  notificationWarning = '';
  isMobileMenuOpen = false;
  adminMenuOpen = false;
  private notificationCheckInFlight: Promise<void> | null = null;

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent) {
    this.adminMenuOpen = false;
    const target = event.target as HTMLElement | null;
    if (!target?.classList.contains('modal-overlay')) return;
    const closeButton = target.querySelector<HTMLElement>('.modal-header .close-btn, .close-btn');
    if (!closeButton) return;
    const hasData = Array.from(target.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('textarea, input[type="text"], input[type="number"]'))
      .some((field) => field.value.trim().length > 0 && !field.readOnly && !field.disabled);
    if (hasData && !window.confirm('Hi ha dades escrites que es perdran. Vols tancar?')) return;
    closeButton.click();
  }

  constructor(
    public authService: AuthService,
    private router: Router,
    public pushNotificationsService: PushNotificationsService,
  ) {
    this.currentPath = this.router.url || '/'

    effect(() => {
      if (this.authService.isAuthenticated()) {
        void this.handleHomeNotificationCheck()
      } else {
        this.notificationWarning = ''
      }
    })

    this.router.events
      .pipe(filter((event) => event instanceof NavigationEnd))
      .subscribe((event) => {
        const navEvent = event as NavigationEnd
        this.currentPath = navEvent.urlAfterRedirects
        this.isMobileMenuOpen = false
        this.adminMenuOpen = false
        void this.handleHomeNotificationCheck()
      })

      void this.handleHomeNotificationCheck()
  }

  goTo(path: string) {
    this.router.navigate([path]);
  }

  openProfileModal() {
    this.profileComponent?.openModal();
  }

  openNotificationsFromProfile() {
    this.profileComponent?.closeModal();
    this.openNotificationsModal();
  }

  openNotificationsModal() {
    this.settingsComponent?.openModal();
  }

  toggleAdminMenu() {
    this.adminMenuOpen = !this.adminMenuOpen;
  }

  closeAdminMenu() {
    this.adminMenuOpen = false;
  }

  isAdminRoute() {
    return ['/dashboard', '/dev', '/secretariat', '/system'].some(path => this.currentPath.startsWith(path));
  }

  toggleMobileMenu() {
    this.isMobileMenuOpen = !this.isMobileMenuOpen;
  }

  closeMobileMenu() {
    this.isMobileMenuOpen = false;
  }

  openProfileFromMenu() {
    this.openProfileModal();
    this.closeMobileMenu();
  }

  logoutFromMenu() {
    this.closeMobileMenu();
    this.authService.logout();
  }

  isHomeRoute() {
    return this.currentPath.startsWith('/home');
  }

  private async handleHomeNotificationCheck() {
    if (this.notificationCheckInFlight) {
      return this.notificationCheckInFlight
    }

    this.notificationCheckInFlight = this.validateNotificationDevice()

    try {
      await this.notificationCheckInFlight
    } finally {
      this.notificationCheckInFlight = null
    }
  }

  private async validateNotificationDevice() {
    if (!this.authService.isLoggedIn()) {
      return
    }

    try {
      await this.pushNotificationsService.syncState({ openModalIfNeeded: true })
    } catch {
      // The existing state remains visible through the notification warning.
    }
    this.updateNotificationWarning()
    this.openNotificationSettingsIfNeeded()
  }

  private updateNotificationWarning() {
    if (!this.isHomeRoute() || !this.authService.isLoggedIn()) {
      this.notificationWarning = ''
      return
    }

    const permission = this.pushNotificationsService.permission()

    if (permission === 'unsupported') {
      this.notificationWarning = ''
      return
    }

    if (permission === 'denied') {
      this.notificationWarning = 'Notificacions bloquejades al navegador. Activa-les a la configuració del lloc per rebre avisos.'
      return
    }

    if (permission !== 'granted') {
      this.notificationWarning = 'Has d\'acceptar permisos de notificació per rebre avisos de convocatòries.'
      return
    }

    if (!this.pushNotificationsService.isSupported()) {
      // Permission granted but FCM not supported — no token possible
      this.notificationWarning = ''
      return
    }

    if (!this.pushNotificationsService.hasRegisteredCurrentToken() && !this.pushNotificationsService.hasKnownRegisteredDevice()) {
      this.notificationWarning = 'Aquest dispositiu encara no està registrat al servidor. Revisa-ho a Notificacions.'
      return
    }

    this.notificationWarning = ''
  }

  private openNotificationSettingsIfNeeded() {
    if (!this.pushNotificationsService.modalVisible()) {
      return
    }

    setTimeout(() => {
      this.settingsComponent?.openModal('device')
    }, 0)
  }

}
