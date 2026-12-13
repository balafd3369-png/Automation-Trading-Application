import { HttpClient, HttpErrorResponse } from '@angular/common/http';

import { Injectable, inject } from '@angular/core';

import {
  BehaviorSubject,
  Observable,
  catchError,
  finalize,
  map,
  of,
  shareReplay,
  tap,
} from 'rxjs';

import { AuthConfigResponse } from './user-dashboard.models';



export interface AuthUser {

  id: string;

  email: string;

  displayName: string;

  role: string;

}



export interface AuthSession {

  token: string;

  expiresAt: string;

  user: AuthUser;

}



const TOKEN_KEY = 'twb-session-token';

const EXPIRES_KEY = 'twb-session-expires';

const USER_CACHE_KEY = 'twb-session-user';



@Injectable({ providedIn: 'root' })

export class AuthService {

  private readonly http = inject(HttpClient);

  private readonly userSubject = new BehaviorSubject<AuthUser | null>(null);

  readonly user$ = this.userSubject.asObservable();

  private meInFlight: Observable<AuthUser | null> | null = null;



  constructor() {

    const token = this.token;

    if (!token) {

      return;

    }

    if (this.isTokenExpired()) {

      this.clearSession();

      return;

    }

    const cached = this.loadCachedUser();

    if (cached) {

      this.userSubject.next(cached);

    }

    this.refreshMe().subscribe();

  }



  get user(): AuthUser | null {

    return this.userSubject.value;

  }



  get token(): string | null {

    return localStorage.getItem(TOKEN_KEY);

  }



  get isAuthenticated(): boolean {

    return !!this.token && !this.isTokenExpired() && !!this.userSubject.value;

  }



  get isAdmin(): boolean {

    return this.userSubject.value?.role === 'Admin';

  }



  loadServerConfig(): Observable<AuthConfigResponse> {

    return this.http.get<AuthConfigResponse>('/api/auth/config').pipe(

      catchError(() =>

        of({

          requireAuthentication: true,

          allowAnonymousLocalUser: false,

        }),

      ),

    );

  }



  ensureSession(): Observable<boolean> {

    if (!this.token) {

      return of(false);

    }

    if (this.isTokenExpired()) {

      this.clearSession();

      return of(false);

    }

    if (this.userSubject.value) {

      if (!this.meInFlight) {

        this.refreshMe().subscribe();

      }

      return of(true);

    }

    return this.refreshMe().pipe(map((user) => user !== null));

  }



  login(email: string, password: string): Observable<AuthSession> {

    return this.http.post<AuthSession>('/api/auth/login', { email, password }).pipe(

      tap((session) => this.persist(session)),

    );

  }



  register(email: string, password: string, displayName: string): Observable<AuthSession> {

    return this.http

      .post<AuthSession>('/api/auth/register', { email, password, displayName })

      .pipe(tap((session) => this.persist(session)));

  }



  changePassword(currentPassword: string, newPassword: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/change-password', {
      currentPassword,
      newPassword,
    });
  }

  logout(): Observable<unknown> {
    if (!this.token) {
      this.clearSession();
      return of(null);
    }

    return this.http.post('/api/auth/logout', {}).pipe(
      tap(() => this.clearSession()),
      catchError(() => {
        this.clearSession();
        return of(null);
      }),
    );
  }



  homeRouteForUser(user: AuthUser): string {
    if (user.role === 'Admin') {
      return '/admin';
    }
    return '/market';
  }



  private refreshMe(): Observable<AuthUser | null> {

    const token = this.token;

    if (!token || this.isTokenExpired()) {

      this.clearSession();

      return of(null);

    }

    if (this.meInFlight) {

      return this.meInFlight;

    }

    this.meInFlight = this.http.get<AuthUser>('/api/auth/me').pipe(

      tap((user) => {

        this.userSubject.next(user);

        localStorage.setItem(USER_CACHE_KEY, JSON.stringify(user));

      }),

      catchError((err: HttpErrorResponse) => {

        if (err.status === 401 || err.status === 403) {

          this.clearSession();

        }

        return of(null);

      }),

      finalize(() => {

        this.meInFlight = null;

      }),

      shareReplay({ bufferSize: 1, refCount: false }),

    );

    return this.meInFlight;

  }



  private persist(session: AuthSession): void {

    localStorage.setItem(TOKEN_KEY, session.token);

    localStorage.setItem(EXPIRES_KEY, session.expiresAt);

    localStorage.setItem(USER_CACHE_KEY, JSON.stringify(session.user));

    this.userSubject.next(session.user);

  }



  private clearSession(): void {

    localStorage.removeItem(TOKEN_KEY);

    localStorage.removeItem(EXPIRES_KEY);

    localStorage.removeItem(USER_CACHE_KEY);

    this.userSubject.next(null);

    this.meInFlight = null;

  }



  private isTokenExpired(): boolean {

    const raw = localStorage.getItem(EXPIRES_KEY);

    if (!raw) {

      return false;

    }

    const expires = Date.parse(raw);

    if (Number.isNaN(expires)) {

      return false;

    }

    return Date.now() >= expires;

  }



  private loadCachedUser(): AuthUser | null {

    try {

      const raw = localStorage.getItem(USER_CACHE_KEY);

      if (!raw) {

        return null;

      }

      return JSON.parse(raw) as AuthUser;

    } catch {

      return null;

    }

  }

}