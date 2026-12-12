import { Routes } from '@angular/router';
import { LoginComponent } from './pages/login/login.component';
import { HomeComponent } from './pages/home/home.component';
import { authGuard } from './guards/auth.guard';
import { adminGuard } from './guards/admin.guard';
import { managerGuard } from './guards/manager.guard';
import { developerGuard } from './guards/developer.guard';
import { globalGuard } from './guards/global.guard';

export const routes: Routes = [
  {
    path: '',
    redirectTo: '/home',
    pathMatch: 'full'
  },
  {
    path: 'login',
    component: LoginComponent
  },
  {
    path: 'home',
    component: HomeComponent,
    canActivate: [authGuard]
  },
  {
    path: 'dashboard',
    loadComponent: () => import('./pages/dashboard/dashboard.component').then((m) => m.DashboardComponent),
    canActivate: [authGuard, managerGuard]
  },
  {
    path: 'availability',
    loadComponent: () => import('./pages/availability/availability.component').then((m) => m.AvailabilityComponent),
    canActivate: [authGuard]
  },
  {
    path: 'pla-alfa',
    loadComponent: () => import('./pages/pla-alfa/pla-alfa.component').then((m) => m.PlaAlfaComponent),
    canActivate: [authGuard]
  },
  {
    path: 'hours-summary',
    loadComponent: () => import('./pages/hours-summary/hours-summary.component').then((m) => m.HoursSummaryComponent),
    canActivate: [authGuard, managerGuard]
  },
  {
    path: 'system',
    loadComponent: () => import('./pages/system-configuration/system-configuration.component').then((m) => m.SystemConfigurationComponent),
    canActivate: [authGuard, adminGuard]
  },
  {
    path: 'secretariat',
    loadComponent: () => import('./pages/adf-global/adf-global.component').then((m) => m.AdfGlobalComponent),
    canActivate: [authGuard, globalGuard]
  },
  {
    path: 'dev',
    loadComponent: () => import('./pages/dev/dev.component').then((m) => m.DevComponent),
    canActivate: [authGuard, developerGuard]
  },
  {
    path: '**',
    redirectTo: '/home'
  }
];
