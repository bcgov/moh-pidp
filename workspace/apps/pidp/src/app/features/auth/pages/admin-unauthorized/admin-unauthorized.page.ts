import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';

import { LayoutHeaderFooterComponent } from '@bcgov/shared/ui';

import { APP_CONFIG, AppConfig } from '@app/app.config';
import { AdminRoutes } from '@app/features/admin/admin.routes';

import { AuthService } from '../../services/auth.service';

@Component({
  selector: 'app-admin-unauthorized',
  standalone: true,
  imports: [LayoutHeaderFooterComponent, MatButtonModule],
  template: `
    <ui-layout-header-footer [emailSupport]="providerIdentitySupport">
      <div class="unauthorized-container">
        <h1>Administrator Access Required</h1>
        <p>
          You must be signed in with an authorized <strong>IDIR</strong> account
          that holds the OneHealthID <strong>ADMIN</strong> role to access the
          administration portal.
        </p>
        <button mat-flat-button color="primary" type="button" (click)="onLogout()">
          Sign out and return to Admin Login
        </button>
      </div>
    </ui-layout-header-footer>
  `,
  styles: [
    `
      .unauthorized-container {
        max-width: 600px;
        margin: 4rem auto;
        padding: 2rem;
        text-align: center;
      }
      p {
        margin: 1rem 0 2rem;
      }
    `,
  ],
})
export class AdminUnauthorizedPage {
  private readonly config = inject<AppConfig>(APP_CONFIG);
  private readonly authService = inject(AuthService);

  public readonly providerIdentitySupport =
    this.config.emails.providerIdentitySupport;

  public onLogout(): void {
    const redirectUrl = `${this.config.applicationUrl}/${this.config.routes.auth}/${AdminRoutes.BASE_PATH}`;
    this.authService.logout(redirectUrl);
  }
}
