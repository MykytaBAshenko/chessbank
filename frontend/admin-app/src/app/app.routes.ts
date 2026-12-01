import { Routes, CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { AdminAuthService } from './core/admin-auth.service';

const adminGuard: CanActivateFn = () => {
  const auth = inject(AdminAuthService);
  return auth.isAdmin() ? true : inject(Router).createUrlTree(['/login']);
};

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./pages/admin-login.component').then(m => m.AdminLoginComponent) },
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'dashboard', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-dashboard.component').then(m => m.AdminDashboardComponent) },
  { path: 'users', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-users.component').then(m => m.AdminUsersComponent) },
  { path: 'balances', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-balances.component').then(m => m.AdminBalancesComponent) },
  { path: 'verifications', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-verifications.component').then(m => m.AdminVerificationsComponent) },
  { path: 'chats', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-chats.component').then(m => m.AdminChatsComponent) },
  { path: 'chess', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-chess.component').then(m => m.AdminChessComponent) },
  { path: 'audit', canActivate: [adminGuard], loadComponent: () => import('./pages/admin-audit.component').then(m => m.AdminAuditComponent) },
  { path: '**', redirectTo: 'dashboard' }
];
