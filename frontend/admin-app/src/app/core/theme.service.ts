import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class AdminThemeService {
  private readonly storageKey = 'chessbank_admin_theme';
  readonly theme = signal<'dark' | 'light'>(this.readInitial());

  constructor() {
    this.apply(this.theme());
  }

  private readInitial(): 'dark' | 'light' {
    const saved = localStorage.getItem(this.storageKey);
    return saved === 'light' || saved === 'dark' ? saved : 'dark';
  }

  toggle() {
    const next = this.theme() === 'dark' ? 'light' : 'dark';
    this.theme.set(next);
    localStorage.setItem(this.storageKey, next);
    this.apply(next);
  }

  private apply(mode: 'dark' | 'light') {
    document.documentElement.dataset['theme'] = mode;
    document.documentElement.style.colorScheme = mode;
  }
}
