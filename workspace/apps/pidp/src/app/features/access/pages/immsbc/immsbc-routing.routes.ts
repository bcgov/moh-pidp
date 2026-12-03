import { Routes } from '@angular/router';

import { partyResolver } from '@app/core/party/party.resolver';

import { ImmsbcClaimPharmacyPage } from './immsbc-claim-pharmacy.page';
import { ImmsbcManagePharmacyPage } from './immsbc-manage-pharmacy.page';
import { ImmsbcPharmacyEnrolmentPage } from './immsbc-pharmacy-enrolment.page';
import { ImmsbcRegisterPharmacyPage } from './immsbc-register-pharmacy.page';
import { ImmsbcPage } from './immsbc.page';
import { immsbcResolver } from './immsbc.resolver';

export const routes: Routes = [
  {
    path: '',
    component: ImmsbcPage,
    resolve: {
      immsBCStatusCode: immsbcResolver,
    },
  },
  {
    path: 'manage-pharmacy',
    component: ImmsbcManagePharmacyPage,
  },
  {
    path: 'pharmacy-enrol/:token',
    component: ImmsbcPharmacyEnrolmentPage,
    resolve: {
      partyId: partyResolver,
    },
  },
  {
    path: 'claim-pharmacy',
    component: ImmsbcClaimPharmacyPage,
  },
  {
    path: 'register-pharmacy',
    component: ImmsbcRegisterPharmacyPage,
  },
];
