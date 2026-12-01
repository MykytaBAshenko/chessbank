import { Injectable, signal, computed, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { tap } from 'rxjs';

export interface UserProfile {
  id: string;
  username: string;
  email: string;
  phone: string;
  firstName: string;
  lastName: string;
  dateOfBirth: string;
  address: string;
  role: string;
  isVerified: boolean;
  verificationStatus: string;
  verificationNotes?: string;
  isActive: boolean;
  createdAtUtc: string;
}

export interface AuthResponse {
  token: string;
  user: UserProfile;
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly tokenKey = 'chessbank_user_token';
  private readonly userKey = 'chessbank_user_profile';

  readonly token = signal<string | null>(localStorage.getItem(this.tokenKey));
  readonly user = signal<UserProfile | null>(this.readStoredUser());
  readonly isLoggedIn = computed(() => !!this.token());

  private readStoredUser(): UserProfile | null {
    const raw = localStorage.getItem(this.userKey);
    if (!raw) return null;
    try { return JSON.parse(raw); } catch { return null; }
  }

  login(usernameOrEmail: string, password: string) {
    return this.http.post<AuthResponse>('/api/auth/login', { usernameOrEmail, password }).pipe(
      tap(res => this.setSession(res))
    );
  }

  register(payload: {
    username: string; email: string; password: string;
    firstName: string; lastName: string; phone: string;
    dateOfBirth: string; address: string;
  }) {
    return this.http.post<AuthResponse>('/api/auth/register', payload).pipe(
      tap(res => this.setSession(res))
    );
  }

  refreshMe() {
    return this.http.get<UserProfile>('/api/users/me').pipe(
      tap(u => {
        this.user.set(u);
        localStorage.setItem(this.userKey, JSON.stringify(u));
      })
    );
  }

  private setSession(res: AuthResponse) {
    localStorage.setItem(this.tokenKey, res.token);
    localStorage.setItem(this.userKey, JSON.stringify(res.user));
    this.token.set(res.token);
    this.user.set(res.user);
  }

  logout() {
    localStorage.removeItem(this.tokenKey);
    localStorage.removeItem(this.userKey);
    this.token.set(null);
    this.user.set(null);
    this.router.navigateByUrl('/login');
  }
}
