import { Component, HostListener, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule, Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { AuthService } from '../../core/services/auth.service';
import { EnterpriseService } from '../../core/services/enterprise.service';
import { LanguageSwitcherComponent } from '../../core/components/language-switcher.component';
import { UiThemeToggleComponent } from '../../shared/ui/ui-theme-toggle.component';

interface AdminNavItem {
  id: string;
  labelKey: string;
  icon: string;
  route: string;
  exact?: boolean;
}

interface AdminNavCategory {
  titleKey: string;
  items: AdminNavItem[];
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-admin-shell',
  standalone: true,
  imports: [CommonModule, RouterModule, TranslocoDirective, LanguageSwitcherComponent, UiThemeToggleComponent],
  templateUrl: './admin-shell.component.html',
  styleUrls: ['./admin-shell.component.css']
})
export class AdminShellComponent {
  authService = inject(AuthService);
  enterpriseService = inject(EnterpriseService);
  router = inject(Router);

  isMobileDrawerOpen = signal(false);

  readonly categories: AdminNavCategory[] = [
    {
      titleKey: 'adminShell.categories.management',
      items: [
        { id: 'users', labelKey: 'adminShell.nav.users', icon: 'fa-users-gear', route: '/admin/users' },
        { id: 'billing', labelKey: 'adminShell.nav.billing', icon: 'fa-gem', route: '/admin/billing' }
      ]
    },
    {
      titleKey: 'adminShell.categories.platform',
      items: [
        { id: 'integrations', labelKey: 'adminShell.nav.integrations', icon: 'fa-plug', route: '/admin/integrations' },
        { id: 'shopier', labelKey: 'adminShell.nav.shopier', icon: 'fa-bag-shopping', route: '/admin/shopier' },
        { id: 'feature_flags', labelKey: 'adminShell.nav.featureFlags', icon: 'fa-flag', route: '/admin/feature-flags' }
      ]
    },
    {
      titleKey: 'adminShell.categories.operations',
      items: [
        { id: 'operations', labelKey: 'adminShell.nav.operations', icon: 'fa-heart-pulse', route: '/admin/operations' },
        { id: 'enterprise', labelKey: 'adminShell.nav.enterprise', icon: 'fa-bullhorn', route: '/admin/enterprise' }
      ]
    },
    {
      titleKey: 'adminShell.categories.security',
      items: [
        { id: 'audit', labelKey: 'adminShell.nav.audit', icon: 'fa-shield-halved', route: '/admin/audit' },
        { id: 'logs', labelKey: 'adminShell.nav.logs', icon: 'fa-terminal', route: '/admin/logs' },
        { id: 'update', labelKey: 'adminShell.nav.update', icon: 'fa-arrows-rotate', route: '/admin/update' }
      ]
    }
  ];

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.isMobileDrawerOpen()) {
      this.isMobileDrawerOpen.set(false);
    }
  }

  toggleDrawer(): void {
    this.isMobileDrawerOpen.update(v => !v);
  }

  closeDrawer(): void {
    this.isMobileDrawerOpen.set(false);
  }

  goToSellerCockpit(): void {
    this.closeDrawer();
    this.router.navigate(['/dashboard']);
  }
}
