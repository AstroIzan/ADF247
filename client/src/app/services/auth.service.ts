import { Injectable, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable, throwError } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { Router } from '@angular/router';

export interface LoginRequest {
  nCarnet: string;
  password: string;
}

export interface LoginResponse {
  accessToken: string;
  refreshToken?: string;
  user: {
    id: number;
    nCarnet: string;
    nIndicatiu?: string;
    phone?: string | null;
    name: string;
    lastName?: string;
    roles: {
      isCapOperatiu?: boolean;
      isCapColla?: boolean;
      isAdmin?: boolean;
      isGroc?: boolean;
      isDeveloper?: boolean;
      isSecretariat?: boolean;
      isManteniment?: boolean;
    } | Array<{
      id: number;
      nCarnet: string;
      isCapOperatiu: boolean;
      isCapColla: boolean;
      isAdmin: boolean;
      isGroc: boolean;
      isDeveloper: boolean;
      isSecretariat?: boolean;
      isManteniment?: boolean;
    }>;
  };
}

export interface CurrentUser {
  id: number;
  nCarnet: string;
  nIndicatiu?: string;
  phone?: string | null;
  name: string;
  lastName?: string;
  roles: {
    isCapOperatiu?: boolean;
    isCapColla?: boolean;
    isAdmin?: boolean;
    isGroc?: boolean;
    isDeveloper?: boolean;
    isSecretariat?: boolean;
      isManteniment?: boolean;
  } | Array<{
    isCapOperatiu?: boolean;
    isCapColla?: boolean;
    isAdmin?: boolean;
    isGroc?: boolean;
    isDeveloper?: boolean;
    isSecretariat?: boolean;
      isManteniment?: boolean;
  }>;
}

export interface BasicUserCache {
  id: number;
  nIndicatiu?: string;
  isAdmin: boolean;
}

@Injectable({
  providedIn: 'root'
})
export class AuthService {
  private baseUrl = '/api';
  private readonly TOKEN_KEY = 'accessToken';
  private readonly REFRESH_TOKEN_KEY = 'refreshToken';
  private readonly USER_KEY = 'currentUser';
  private readonly BASIC_USER_CACHE_KEY = 'basicUserCache';
  
  public currentUser = signal<CurrentUser | null>(null);
  public isAuthenticated = signal(false);

  constructor(
    private http: HttpClient,
    private router: Router
  ) {
    this.checkStoredSession();
  }

  private checkStoredSession() {
    const token = this.getToken();
    const user = this.getStoredUser();
    
    if (token && user) {
      this.currentUser.set(user);
      this.isAuthenticated.set(true);
      this.ensureBasicUserCache();
    }
  }

  login(credentials: LoginRequest): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${this.baseUrl}/auth/login`, credentials).pipe(
      tap(response => {
        this.persistSession(response);
      }),
      catchError(err => this.handleError(err))
    );
  }

  refreshToken(): Observable<LoginResponse> {
    const refreshToken = this.getRefreshToken();

    if (!refreshToken) {
      this.logout();
      return throwError(() => new Error('No hi ha refresh token disponible per renovar la sessio.'));
    }

    return this.http.post<LoginResponse>(`${this.baseUrl}/auth/refresh`, { refreshToken }).pipe(
      tap(response => {
        this.persistSession(response);
      }),
      catchError(err => {
        this.logout();
        return throwError(() => err);
      })
    );
  }

  logout() {
    localStorage.removeItem(this.TOKEN_KEY);
    localStorage.removeItem(this.REFRESH_TOKEN_KEY);
    localStorage.removeItem(this.USER_KEY);
    localStorage.removeItem(this.BASIC_USER_CACHE_KEY);
    this.currentUser.set(null);
    this.isAuthenticated.set(false);
    this.router.navigate(['/login']);
  }

  getToken(): string | null {
    return localStorage.getItem(this.TOKEN_KEY);
  }

  getRefreshToken(): string | null {
    return localStorage.getItem(this.REFRESH_TOKEN_KEY);
  }

  getCurrentUser(): CurrentUser | null {
    return this.currentUser();
  }

  getBasicUserCache(): BasicUserCache | null {
    const raw = localStorage.getItem(this.BASIC_USER_CACHE_KEY);

    if (raw) {
      try {
        const parsed = JSON.parse(raw) as BasicUserCache;
        if (typeof parsed?.id === 'number') {
          return parsed;
        }
      } catch {
        // Si hay cache corrupta, la reconstruimos desde currentUser cuando sea posible.
      }
    }

    const user = this.getCurrentUser();
    if (!user) {
      return null;
    }

    const rebuilt = this.buildBasicUserCache(user);
    localStorage.setItem(this.BASIC_USER_CACHE_KEY, JSON.stringify(rebuilt));
    return rebuilt;
  }

  getCachedUserId(): number | null {
    return this.getBasicUserCache()?.id ?? null;
  }

  getCachedNIndicatiu(): string | null {
    return this.getBasicUserCache()?.nIndicatiu ?? null;
  }

  getCachedIsAdmin(): boolean {
    const user = this.getCurrentUser();
    return user ? this.resolveIsAdmin(user.roles) : this.getBasicUserCache()?.isAdmin ?? false;
  }

  getCachedNCarnet(): string | null {
    const user = this.getCurrentUser();
    return user?.nCarnet ?? null;
  }

  getCachedName(): string | null {
    const user = this.getCurrentUser();
    return user?.name ?? null;
  }

  getCachedLastName(): string | null {
    const user = this.getCurrentUser();
    return user?.lastName ?? null;
  }

  isAdmin(): boolean {
    return this.getCachedIsAdmin();
  }

  isDeveloper(): boolean {
    return this.hasRole('isDeveloper');
  }

  isSecretariat(): boolean {
    return this.hasRole('isSecretariat');
  }

  isGlobalViewer(): boolean {
    return this.isAdmin() || this.isSecretariat();
  }

  isCapColla(): boolean {
    return this.hasRole('isCapColla');
  }

  isCapOperatiu(): boolean {
    return this.hasRole('isCapOperatiu');
  }

  isManteniment(): boolean {
    return this.hasRole('isManteniment');
  }

  isManager(): boolean {
    return this.isAdmin() || this.hasRole('isCapOperatiu') || this.hasRole('isCapColla');
  }

  private hasRole(flag: 'isDeveloper' | 'isCapOperatiu' | 'isCapColla' | 'isSecretariat' | 'isManteniment'): boolean {
    const roles = this.getCurrentUser()?.roles;
    return Array.isArray(roles)
      ? roles.some((role) => Boolean(role[flag]))
      : Boolean(roles?.[flag]);
  }

  private getStoredUser(): CurrentUser | null {
    const stored = localStorage.getItem(this.USER_KEY);
    return stored ? JSON.parse(stored) : null;
  }

  private handleError(error: any) {
    const errorMessage = error.error?.message || error.message || 'Error en l\'autenticació';
    return throwError(() => new Error(errorMessage));
  }

  isLoggedIn(): boolean {
    return this.isAuthenticated();
  }

  private persistSession(response: LoginResponse) {
    localStorage.setItem(this.TOKEN_KEY, response.accessToken);
    if (response.refreshToken) {
      localStorage.setItem(this.REFRESH_TOKEN_KEY, response.refreshToken);
    } else {
      localStorage.removeItem(this.REFRESH_TOKEN_KEY);
    }
    localStorage.setItem(this.USER_KEY, JSON.stringify(response.user));
    this.currentUser.set(response.user);
    this.isAuthenticated.set(true);

    const basic = this.buildBasicUserCache(response.user);
    localStorage.setItem(this.BASIC_USER_CACHE_KEY, JSON.stringify(basic));
  }

  private ensureBasicUserCache() {
    const user = this.getCurrentUser();
    if (!user) {
      return;
    }

    const basic = this.buildBasicUserCache(user);
    localStorage.setItem(this.BASIC_USER_CACHE_KEY, JSON.stringify(basic));
  }

  private buildBasicUserCache(user: CurrentUser | LoginResponse['user']): BasicUserCache {
    return {
      id: user.id,
      nIndicatiu: user.nIndicatiu,
      isAdmin: this.resolveIsAdmin(user.roles),
    };
  }

  private resolveIsAdmin(roles: CurrentUser['roles'] | LoginResponse['user']['roles']): boolean {
    if (!roles) {
      return false;
    }

    if (Array.isArray(roles)) {
      return roles.some((role) => Boolean(role.isAdmin));
    }

    return Boolean(roles.isAdmin);
  }

  updateCachedUser(updatedUser: any): void {
    // Actualizar la signal de usuario actual
    if (this.currentUser()) {
      const user = this.currentUser()!;
      const merged = {
        ...user,
        name: updatedUser.name || user.name,
        lastName: updatedUser.lastName || user.lastName,
        nIndicatiu: updatedUser.nIndicatiu !== undefined ? updatedUser.nIndicatiu : user.nIndicatiu,
        phone: updatedUser.phone !== undefined ? updatedUser.phone : user.phone,
        nCarnet: updatedUser.nCarnet || user.nCarnet,
        roles: updatedUser.roles || user.roles,
      };
      this.currentUser.set(merged);

      // Actualizar localStorage
      localStorage.setItem(this.USER_KEY, JSON.stringify(merged));

      // Actualizar el caché básico
      if (this.currentUser()) {
        const basic = this.buildBasicUserCache(this.currentUser()!);
        localStorage.setItem(this.BASIC_USER_CACHE_KEY, JSON.stringify(basic));
      }
    }
  }
}
