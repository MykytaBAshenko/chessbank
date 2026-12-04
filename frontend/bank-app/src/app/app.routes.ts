import { Routes, CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { AuthService } from './core/auth.service';

const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.isLoggedIn() ? true : inject(Router).createUrlTree(['/login']);
};

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./pages/login.component').then(m => m.LoginComponent) },
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'dashboard', canActivate: [authGuard], loadComponent: () => import('./pages/dashboard.component').then(m => m.DashboardComponent) },
  { path: 'balance', canActivate: [authGuard], loadComponent: () => import('./pages/balance.component').then(m => m.BalanceComponent) },
  { path: 'cards', canActivate: [authGuard], loadComponent: () => import('./pages/cards.component').then(m => m.CardsComponent) },
  { path: 'friends', canActivate: [authGuard], loadComponent: () => import('./pages/friends.component').then(m => m.FriendsComponent) },
  { path: 'chat', canActivate: [authGuard], loadComponent: () => import('./pages/chat.component').then(m => m.ChatComponent) },
  { path: 'chess', canActivate: [authGuard], loadComponent: () => import('./pages/chess.component').then(m => m.ChessComponent) },
  { path: 'verification', canActivate: [authGuard], loadComponent: () => import('./pages/verification.component').then(m => m.VerificationComponent) },
  { path: 'profile', canActivate: [authGuard], loadComponent: () => import('./pages/profile.component').then(m => m.ProfileComponent) },
  { path: '**', redirectTo: 'dashboard' }
];
