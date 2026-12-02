import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { catchError, defer, map, of } from 'rxjs';

import { AuthRoutes } from '@app/features/auth/auth.routes';
import { IdentityProvider } from '@app/features/auth/enums/identity-provider.enum';
import { AccessTokenService } from '@app/features/auth/services/access-token.service';
import { AuthorizedUserService } from '@app/features/auth/services/authorized-user.service';
import { Role } from '@app/shared/enums/roles.enum';

export const adminGuard: CanActivateFn = () => {
  const router = inject(Router);
  const authorizedUserService = inject(AuthorizedUserService);
  const accessTokenService = inject(AccessTokenService);
  const unauthorizedTree = router.createUrlTree([
    AuthRoutes.routePath(AuthRoutes.ADMIN_UNAUTHORIZED),
  ]);

  if (!authorizedUserService.roles.includes(Role.ADMIN)) {
    return unauthorizedTree;
  }

  return defer(() => accessTokenService.decodeToken()).pipe(
    map((token) =>
      token?.identity_provider === IdentityProvider.IDIR
        ? true
        : unauthorizedTree,
    ),
    catchError(() => of(unauthorizedTree)),
  );
};
