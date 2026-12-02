/* eslint-disable @typescript-eslint/no-explicit-any */
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  Router,
  RouterOutlet,
  RouterStateSnapshot,
  Routes,
  provideRouter,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { Observable, of } from 'rxjs';

import { Spy, createSpyFromClass, provideAutoSpy } from 'jest-auto-spies';

import { AdminRoutes } from '@app/features/admin/admin.routes';
import { AuthRoutes } from '@app/features/auth/auth.routes';
import { IdentityProvider } from '@app/features/auth/enums/identity-provider.enum';
import { AuthenticationGuard } from '@app/features/auth/guards/authentication.guard';
import { authorizationRedirectGuard } from '@app/features/auth/guards/authorization-redirect.guard';
import { AccessTokenService } from '@app/features/auth/services/access-token.service';
import { AuthService } from '@app/features/auth/services/auth.service';
import { AuthorizedUserService } from '@app/features/auth/services/authorized-user.service';
import { Role } from '@app/shared/enums/roles.enum';

import { adminGuard } from './admin.guard';

@Component({ standalone: true, imports: [RouterOutlet], template: '<router-outlet />' })
class StubShellComponent {}

@Component({ standalone: true, template: 'stub-page' })
class StubPageComponent {}

describe('adminGuard', () => {
  let activatedRouteSpy: Spy<ActivatedRouteSnapshot>;
  let routerStateSpy: Spy<RouterStateSnapshot>;
  let authorizedUserServiceSpy: Spy<AuthorizedUserService>;
  let accessTokenServiceSpy: Spy<AccessTokenService>;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        {
          provide: AuthorizedUserService,
          useValue: createSpyFromClass(AuthorizedUserService, {
            gettersToSpyOn: ['roles'],
          }),
        },
        provideAutoSpy(AccessTokenService),
        provideAutoSpy(Router),
        provideAutoSpy(ActivatedRouteSnapshot),
        provideAutoSpy(RouterStateSnapshot),
      ],
    });
    activatedRouteSpy = TestBed.inject<any>(ActivatedRouteSnapshot);
    routerStateSpy = TestBed.inject<any>(RouterStateSnapshot);
    authorizedUserServiceSpy = TestBed.inject<any>(AuthorizedUserService);
    accessTokenServiceSpy = TestBed.inject<any>(AccessTokenService);
    router = TestBed.inject(Router);
  });

  describe('METHOD: CanActivateFn', () => {
    given('the user has no role', () => {
      authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([]);

      when('the guard is called', () => {
        TestBed.runInInjectionContext(() =>
          adminGuard(activatedRouteSpy, routerStateSpy),
        );

        then('the user should be redirected to the admin unauthorized route', () => {
          expect(router.createUrlTree).toHaveBeenCalledWith([
            AuthRoutes.routePath(AuthRoutes.ADMIN_UNAUTHORIZED),
          ]);
        });
      });
    });

    given('the user has the role FEATURE_PIDP_DEMO', () => {
      authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
        Role.FEATURE_PIDP_DEMO,
      ]);

      when('the guard is called', () => {
        TestBed.runInInjectionContext(() =>
          adminGuard(activatedRouteSpy, routerStateSpy),
        );

        then('the user should be redirected to the admin unauthorized route', () => {
          expect(router.createUrlTree).toHaveBeenCalledWith([
            AuthRoutes.routePath(AuthRoutes.ADMIN_UNAUTHORIZED),
          ]);
        });
      });
    });

    given('the user has ADMIN role with a non-IDIR identity provider', (done) => {
      const unauthorizedUrlTree = {} as any;
      (router.createUrlTree as jest.Mock).mockReturnValue(unauthorizedUrlTree);
      authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
        Role.ADMIN,
      ]);
      accessTokenServiceSpy.decodeToken.mockReturnValue(
        of({ identity_provider: IdentityProvider.BCSC } as any),
      );

      when('the guard is called', () => {
        const result$ = TestBed.runInInjectionContext(() =>
          adminGuard(activatedRouteSpy, routerStateSpy),
        ) as Observable<any>;

        result$.subscribe((result) => {
          expect(result).toBe(unauthorizedUrlTree);
          done();
        });
      });
    });

    given('the user has the ADMIN role and IDIR identity provider', (done) => {
      authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
        Role.ADMIN,
      ]);
      accessTokenServiceSpy.decodeToken.mockReturnValue(
        of({ identity_provider: IdentityProvider.IDIR } as any),
      );

      when('the guard is called', () => {
        const result$ = TestBed.runInInjectionContext(() =>
          adminGuard(activatedRouteSpy, routerStateSpy),
        ) as Observable<any>;

        result$.subscribe((result) => {
          expect(result).toBe(true);
          done();
        });
      });
    });

    given('decodeToken throws synchronously when token is missing', (done) => {
      const unauthorizedUrlTree = {} as any;
      (router.createUrlTree as jest.Mock).mockReturnValue(unauthorizedUrlTree);
      authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
        Role.ADMIN,
      ]);
      accessTokenServiceSpy.decodeToken.mockImplementation(() => {
        throw new Error('Keycloak token is not available');
      });

      when('the guard is called', () => {
        const result$ = TestBed.runInInjectionContext(() =>
          adminGuard(activatedRouteSpy, routerStateSpy),
        ) as Observable<any>;

        result$.subscribe((result) => {
          expect(result).toBe(unauthorizedUrlTree);
          done();
        });
      });
    });
  });
});

describe('adminGuard Router evaluation', () => {
  let authServiceSpy: Spy<AuthService>;
  let authorizedUserServiceSpy: Spy<AuthorizedUserService>;
  let accessTokenServiceSpy: Spy<AccessTokenService>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideAutoSpy(AuthService),
        {
          provide: AuthorizedUserService,
          useValue: createSpyFromClass(AuthorizedUserService, {
            gettersToSpyOn: ['roles'],
          }),
        },
        provideAutoSpy(AccessTokenService),
        provideRouter([
          {
            path: AuthRoutes.BASE_PATH,
            children: [
              {
                path: AuthRoutes.ADMIN_LOGIN,
                canActivate: [authorizationRedirectGuard],
                component: StubPageComponent,
                data: {
                  routes: {
                    auth: `/${AdminRoutes.BASE_PATH}`,
                  },
                },
              },
              {
                path: AuthRoutes.ADMIN_UNAUTHORIZED,
                component: StubPageComponent,
              },
            ],
          },
          {
            path: AdminRoutes.BASE_PATH,
            canMatch: [AuthenticationGuard.canMatch],
            data: {
              routes: {
                auth: AuthRoutes.routePath(AuthRoutes.ADMIN_LOGIN),
              },
            },
            loadChildren: (): Promise<Routes> =>
              Promise.resolve([
                {
                  path: '',
                  component: StubShellComponent,
                  canActivate: [AuthenticationGuard.canActivate, adminGuard],
                  canActivateChild: [
                    AuthenticationGuard.canActivateChild,
                    adminGuard,
                  ],
                  data: {
                    routes: {
                      auth: AuthRoutes.routePath(AuthRoutes.ADMIN_LOGIN),
                    },
                  },
                  children: [
                    {
                      path: AdminRoutes.PARTIES,
                      component: StubPageComponent,
                    },
                    {
                      path: AdminRoutes.PHARMACIES,
                      component: StubPageComponent,
                    },
                    {
                      path: '',
                      redirectTo: AdminRoutes.PARTIES,
                      pathMatch: 'full',
                    },
                  ],
                },
              ]),
          },
        ]),
      ],
    });

    authServiceSpy = TestBed.inject<any>(AuthService);
    authorizedUserServiceSpy = TestBed.inject<any>(AuthorizedUserService);
    accessTokenServiceSpy = TestBed.inject<any>(AccessTokenService);
  });

  it('redirects unauthenticated /admin requests to /auth/admin', async () => {
    authServiceSpy.isLoggedIn.mockReturnValue(of(false));

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin');

    expect(TestBed.inject(Router).url).toBe('/auth/admin?return-url=%2Fadmin');
  });

  it('evaluates adminGuard and redirects BCSC user with ADMIN role to /auth/admin-unauthorized', async () => {
    authServiceSpy.isLoggedIn.mockReturnValue(of(true));
    authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
      Role.ADMIN,
    ]);
    accessTokenServiceSpy.decodeToken.mockReturnValue(
      of({ identity_provider: IdentityProvider.BCSC } as any),
    );

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin/pharmacies');

    expect(TestBed.inject(Router).url).toBe('/auth/admin-unauthorized');
  });

  it('evaluates adminGuard on parent and child routes for IDIR ADMIN user and redirects /auth/admin to /admin/parties', async () => {
    authServiceSpy.isLoggedIn.mockReturnValue(of(true));
    authorizedUserServiceSpy.accessorSpies.getters.roles.mockReturnValue([
      Role.ADMIN,
    ]);
    accessTokenServiceSpy.decodeToken.mockReturnValue(
      of({ identity_provider: IdentityProvider.IDIR } as any),
    );

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/auth/admin');
    expect(TestBed.inject(Router).url).toBe('/admin/parties');

    await harness.navigateByUrl('/admin/pharmacies');
    expect(TestBed.inject(Router).url).toBe('/admin/pharmacies');
    // Evaluated on parent canActivate + child canActivateChild (/admin/parties) + child canActivateChild (/admin/pharmacies)
    expect(accessTokenServiceSpy.decodeToken.mock.calls.length).toBeGreaterThanOrEqual(3);
  });
});
