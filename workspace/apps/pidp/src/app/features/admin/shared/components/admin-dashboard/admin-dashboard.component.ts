import { AsyncPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { type IsActiveMatchOptions } from '@angular/router';

import { Observable, map } from 'rxjs';

import {
  DashboardComponent,
  type DashboardHeaderTheme,
  DashboardImageComponent,
  DashboardMenuItem,
  DashboardRouteMenuItem,
  type IDashboard,
} from '@bcgov/shared/ui';

import { APP_CONFIG, AppConfig } from '@app/app.config';
import { AdminRoutes } from '@app/features/admin/admin.routes';
import { AccessTokenService } from '@app/features/auth/services/access-token.service';
import { AuthService } from '@app/features/auth/services/auth.service';

@Component({
  selector: 'app-admin-dashboard',
  templateUrl: './admin-dashboard.component.html',
  styleUrls: ['./admin-dashboard.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [AsyncPipe, DashboardComponent, DashboardImageComponent],
})
export class AdminDashboardComponent implements IDashboard {
  private readonly config = inject<AppConfig>(APP_CONFIG);
  private readonly authService = inject(AuthService);

  public logoutRedirectUrl: string;
  public username: Observable<string>;
  public headerConfig: {
    theme: DashboardHeaderTheme;
    allowMobileToggle: boolean;
  };
  public brandConfig: { imgSrc: string; imgAlt: string };
  public showMenuItemIcons: boolean;
  public responsiveMenuItems: boolean;
  public menuItems: DashboardMenuItem[];

  public constructor() {
    const accessTokenService = inject(AccessTokenService);

    this.logoutRedirectUrl = `${this.config.applicationUrl}/${this.config.routes.auth}/${AdminRoutes.BASE_PATH}`;
    this.username = accessTokenService
      .decodeToken()
      .pipe(map((token) => token?.name ?? ''));
    this.headerConfig = { theme: 'dark', allowMobileToggle: true };
    this.brandConfig = {
      imgSrc: '/assets/images/pidp-logo-white.svg',
      imgAlt: 'OneHealthID Service Logo',
    };
    this.showMenuItemIcons = true;
    this.responsiveMenuItems = true;
    this.menuItems = this.createMenuItems();
  }

  public onLogout(): void {
    this.authService.logout(this.logoutRedirectUrl);
  }

  private createMenuItems(): DashboardMenuItem[] {
    const linkActiveOptions: IsActiveMatchOptions = {
      matrixParams: 'exact',
      queryParams: 'ignored',
      paths: 'exact',
      fragment: 'ignored',
    };

    return [
      new DashboardRouteMenuItem(
        'Parties',
        {
          commands: [AdminRoutes.routePath(AdminRoutes.PARTIES)],
          linkActiveOptions,
        },
        'people',
      ),
      new DashboardRouteMenuItem(
        'Pharmacies',
        {
          commands: [AdminRoutes.routePath(AdminRoutes.PHARMACIES)],
          linkActiveOptions,
        },
        'local_pharmacy',
      ),
      new DashboardRouteMenuItem(
        'Create Pharmacy',
        {
          commands: [AdminRoutes.routePath(AdminRoutes.CREATE_PHARMACY)],
          linkActiveOptions,
        },
        'add_business',
      ),
      new DashboardRouteMenuItem(
        'Pharmacy JSON Sync',
        {
          commands: [AdminRoutes.routePath(AdminRoutes.SYNC_PHARMACIES)],
          linkActiveOptions,
        },
        'sync',
      ),
    ];
  }
}
