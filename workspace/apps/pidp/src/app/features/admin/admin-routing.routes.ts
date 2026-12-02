import { Routes } from '@angular/router';

import { adminGuard } from '@app/core/guards/admin.guard';

import { AuthRoutes } from '../auth/auth.routes';
import { AuthenticationGuard } from '../auth/guards/authentication.guard';
import { AdminRoutes } from './admin.routes';
import { AdminCreatePharmacyPage } from './pages/create-pharmacy/admin-create-pharmacy.page';
import { PartiesPage } from './pages/parties/parties.page';
import { PharmaciesAdminPage } from './pages/pharmacies/pharmacies-admin.page';
import { PharmacySyncPage } from './pages/pharmacy-sync/pharmacy-sync.page';
import { AdminDashboardComponent } from './shared/components/admin-dashboard/admin-dashboard.component';

export const routes: Routes = [
  {
    path: '',
    component: AdminDashboardComponent,
    canActivate: [AuthenticationGuard.canActivate, adminGuard],
    canActivateChild: [AuthenticationGuard.canActivateChild, adminGuard],
    data: {
      routes: {
        auth: AuthRoutes.routePath(AuthRoutes.ADMIN_LOGIN),
      },
    },
    children: [
      {
        path: AdminRoutes.PARTIES,
        component: PartiesPage,
        data: { title: 'OneHealthID Service' },
      },
      {
        path: AdminRoutes.CREATE_PHARMACY,
        component: AdminCreatePharmacyPage,
        data: { title: 'OneHealthID Service' },
      },
      {
        path: AdminRoutes.SYNC_PHARMACIES,
        component: PharmacySyncPage,
        data: { title: 'OneHealthID Service' },
      },
      {
        path: AdminRoutes.PHARMACIES,
        component: PharmaciesAdminPage,
        data: { title: 'OneHealthID Service' },
      },
      {
        path: '',
        redirectTo: AdminRoutes.PARTIES,
        pathMatch: 'full',
      },
    ],
  },
];
