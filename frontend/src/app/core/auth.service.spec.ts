import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let service: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('sends traders to the market workbench after login', () => {
    expect(
      service.homeRouteForUser({
        id: '1',
        email: 't@example.com',
        displayName: 'Trader',
        role: 'Trader',
      }),
    ).toBe('/market');
  });

  it('keeps session across refresh when token is valid', () => {
    http.verify();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    localStorage.setItem('twb-session-token', 'test-token');
    localStorage.setItem('twb-session-expires', new Date(Date.now() + 3_600_000).toISOString());
    localStorage.setItem(
      'twb-session-user',
      JSON.stringify({
        id: '1',
        email: 't@example.com',
        displayName: 'Trader',
        role: 'Trader',
      }),
    );
    const freshHttp = TestBed.inject(HttpTestingController);
    const fresh = TestBed.inject(AuthService);
    const bootMe = freshHttp.expectOne('/api/auth/me');
    bootMe.flush({ id: '1', email: 't@example.com', displayName: 'Trader', role: 'Trader' });
    let ok = false;
    fresh.ensureSession().subscribe((v) => (ok = v));
    expect(ok).toBeTrue();
    const bgMe = freshHttp.expectOne('/api/auth/me');
    bgMe.flush({ id: '1', email: 't@example.com', displayName: 'Trader', role: 'Trader' });
    freshHttp.verify();
  });

  it('does not clear token on transient /me errors', () => {
    http.verify();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    localStorage.setItem('twb-session-token', 'test-token');
    localStorage.setItem('twb-session-expires', new Date(Date.now() + 3_600_000).toISOString());
    const freshHttp = TestBed.inject(HttpTestingController);
    const svc = TestBed.inject(AuthService);
    const bootMe = freshHttp.match('/api/auth/me');
    bootMe.forEach((r) => r.flush('Server error', { status: 500, statusText: 'Error' }));
    let user: unknown;
    svc['refreshMe']().subscribe((u) => (user = u));
    const me = freshHttp.expectOne('/api/auth/me');
    me.flush('Server error', { status: 500, statusText: 'Error' });
    expect(user).toBeNull();
    expect(localStorage.getItem('twb-session-token')).toBe('test-token');
    freshHttp.verify();
  });

  it('sends admins to the admin console after login', () => {
    expect(
      service.homeRouteForUser({
        id: '1',
        email: 'a@example.com',
        displayName: 'Admin',
        role: 'Admin',
      }),
    ).toBe('/admin');
  });
});