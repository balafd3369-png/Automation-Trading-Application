import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  OnInit,
  inject,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize, take } from 'rxjs';
import { AuthService, AuthUser } from '../core/auth.service';
import { environment } from '../../environments/environment';

type AuthMode = 'login' | 'register';

@Component({
  selector: 'app-login-page',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './login-page.component.html',
  styleUrl: './login-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginPageComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly cdr = inject(ChangeDetectorRef);

  ngOnInit(): void {
    if (!environment.requireAuth) {
      return;
    }
    this.auth.ensureSession().pipe(take(1)).subscribe((ok) => {
      const user = this.auth.user;
      if (ok && user) {
        this.navigateAfterAuth(user);
      }
    });
  }

  email = '';
  password = '';
  displayName = '';
  mode: AuthMode = 'login';
  message = '';
  busy = false;

  setMode(mode: AuthMode): void {
    this.mode = mode;
    this.message = '';
    this.cdr.markForCheck();
  }

  onSubmit(): void {
    if (this.mode === 'register') {
      this.register();
    } else {
      this.submit();
    }
  }

  submit(): void {
    this.message = '';
    const email = this.email.trim();
    const password = this.password;
    if (!email || !password) {
      this.message = 'Enter your email and password.';
      this.cdr.markForCheck();
      return;
    }
    this.busy = true;
    this.auth
      .login(email, password)
      .pipe(
        finalize(() => {
          this.busy = false;
          this.cdr.markForCheck();
        }),
      )
      .subscribe({
        next: (session) => this.navigateAfterAuth(session.user),
        error: (err) => {
          this.message = this.readAuthError(err, 'Sign in failed. Check email and password.');
        },
      });
  }

  register(): void {
    this.message = '';
    const email = this.email.trim();
    const password = this.password;
    if (!email || !password) {
      this.message = 'Enter email and password to create an account.';
      this.cdr.markForCheck();
      return;
    }
    if (password.length < 8) {
      this.message = 'Password must be at least 8 characters.';
      this.cdr.markForCheck();
      return;
    }
    const displayName = (this.displayName || email).trim();
    this.busy = true;
    this.auth
      .register(email, password, displayName)
      .pipe(
        finalize(() => {
          this.busy = false;
          this.cdr.markForCheck();
        }),
      )
      .subscribe({
        next: (session) => this.navigateAfterAuth(session.user),
        error: (err) => {
          this.message = this.readAuthError(err, 'Registration failed. Try a different email.');
        },
      });
  }

  private navigateAfterAuth(user: AuthUser): void {
    void this.router.navigateByUrl(this.auth.homeRouteForUser(user), { replaceUrl: true });
  }

  private readAuthError(err: unknown, fallback: string): string {
    const http = err as { status?: number; error?: { message?: string } | string };
    if (http.status === 0) {
      return environment.production
        ? 'Cannot reach the server. Check your connection and try again.'
        : 'Cannot reach the API. Start the backend on port 45211, then try again.';
    }
    if (typeof http.error === 'string' && http.error.trim()) {
      return http.error;
    }
    if (http.error && typeof http.error === 'object' && http.error.message) {
      return http.error.message;
    }
    return fallback;
  }
}