import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute } from '@angular/router';

import { of } from 'rxjs';

import { randTextRange } from '@ngneat/falso';
import { Spy, provideAutoSpy } from 'jest-auto-spies';

import { APP_CONFIG, APP_DI_CONFIG } from '@app/app.config';
import { IdentityProvider } from '@app/features/auth/enums/identity-provider.enum';

import { EnvironmentName } from '../../../../../environments/environment.model';
import { AdminResource } from '../../shared/resources/admin-resource.service';
import { PartiesPage } from './parties.page';

describe('PartiesComponent', () => {
  let component: PartiesPage;
  let adminResourceSpy: Spy<AdminResource>;

  let mockActivatedRoute: unknown;

  beforeEach(() => {
    mockActivatedRoute = {
      snapshot: {
        data: {
          title: randTextRange({ min: 1, max: 4 }),
          routes: {
            auth: '/auth/admin',
          },
        },
      },
    };

    TestBed.configureTestingModule({
      providers: [
        PartiesPage,
        {
          provide: ActivatedRoute,
          useValue: mockActivatedRoute,
        },
        {
          provide: APP_CONFIG,
          useValue: APP_DI_CONFIG,
        },
        provideAutoSpy(AdminResource),
        provideAutoSpy(MatDialog),
        provideAutoSpy(MatSnackBar),
      ],
    });

    adminResourceSpy = TestBed.inject<unknown>(AdminResource) as Spy<AdminResource>;
    adminResourceSpy.getParties.mockReturnValue(
      of({ items: [], totalCount: 0, page: 1, pageSize: 25 }),
    );
    component = TestBed.inject(PartiesPage);
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should allow unlinking only BCProvider credentials in production', () => {
    component.environment = EnvironmentName.PRODUCTION;

    expect(
      component.canUnlinkCredential({
        id: 1,
        identityProvider: IdentityProvider.BC_PROVIDER,
        idpId: 'user@bcprovider.ca',
      }),
    ).toBe(true);

    expect(
      component.canUnlinkCredential({
        id: 2,
        identityProvider: IdentityProvider.BCSC,
      }),
    ).toBe(false);
  });
});
