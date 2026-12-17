import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

import { Observable, catchError, throwError } from 'rxjs';

import { NoContent, NoContentResponse } from '@bcgov/shared/data-access';

import { ApiHttpClient } from '@app/core/resources/api-http-client.service';

export interface PartyCredentialItem {
  id: number;
  identityProvider: string;
  idpId?: string;
}

export interface CredentialDeleteResult {
  credentialId: number;
  partyId: number;
  identityProvider: string;
  idpId: string;
  userId: string;
  deletedFromBcProvider: boolean;
}

export interface PartyList {
  id: number;
  providerName?: string;
  email?: string;
  cpn?: string;
  providerCollegeCode?: number;
  licenceNumber?: string;
  saEformsAccessRequest?: boolean;
  credentials?: PartyCredentialItem[];
}

export interface PagedPartyList {
  items: PartyList[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface PartyLookupModel {
  id: number;
  fullName: string;
  displayFullName: string;
  email?: string;
  cpn?: string;
  collegeCode?: number;
  licenceNumber?: string;
  isPharmacistInGoodStanding: boolean;
  hasBcProviderCredential: boolean;
}

export interface PharmacyAdminItem {
  id: number;
  name: string;
  pharmaCareCode: string;
  address: string;
  email: string;
  phone: string;
  fax: string;
  isClaimed: boolean;
  managerId?: number | null;
  managerName?: string | null;
  managerEmail?: string | null;
  staffCount: number;
}

export interface PagedPharmacyAdminList {
  items: PharmacyAdminItem[];
  totalCount: number;
  claimedCount: number;
  unclaimedCount: number;
  page: number;
  pageSize: number;
}

export interface PharmacySyncPayloadItem {
  pharmaCareCode: string;
  name: string;
  address: string;
  email?: string;
  phone?: string;
  fax?: string;
}

export interface PharmacyFieldDiff {
  field: string;
  currentValue: string;
  incomingValue: string;
}

export interface PharmacySyncItemResult {
  pharmaCareCode: string;
  name: string;
  status: 'WouldCreate' | 'Created' | 'WouldUpdate' | 'Updated' | 'Unchanged' | 'Invalid' | string;
  pharmacyId?: number | null;
  isClaimed: boolean;
  errorMessage?: string | null;
  changes: PharmacyFieldDiff[];
}

export interface PharmacyJsonSyncResult {
  applied: boolean;
  totalItems: number;
  createCount: number;
  updateCount: number;
  unchangedCount: number;
  invalidCount: number;
  items: PharmacySyncItemResult[];
}

export interface CreatePharmacyPayload {
  name: string;
  address: string;
  email: string;
  phone?: string;
  fax?: string;
  pharmaCareCode: string;
  managerId?: number | null;
}

@Injectable({
  providedIn: 'root',
})
export class AdminResource {
  private readonly apiResource = inject(ApiHttpClient);

  public getParties(params?: {
    search?: string;
    page?: number;
    pageSize?: number;
  }): Observable<PagedPartyList> {
    const queryParams: Record<string, string | number> = {
      page: params?.page ?? 1,
      pageSize: params?.pageSize ?? 25,
    };
    if (params?.search?.trim()) {
      queryParams.search = params.search.trim();
    }

    return this.apiResource.get<PagedPartyList>('/admin/parties', {
      params: queryParams,
    });
  }

  public lookupParty(partyId: number): Observable<PartyLookupModel> {
    return this.apiResource.get<PartyLookupModel>(`/admin/parties/${partyId}`);
  }

  public deleteParty(id: number): NoContent {
    return this.apiResource.delete<void>(this.getResourcePath(id)).pipe(
      NoContentResponse,
      catchError((error: HttpErrorResponse) => throwError(() => error)),
    );
  }

  public deleteParties(): NoContent {
    return this.apiResource.delete<void>('/admin/parties').pipe(
      NoContentResponse,
      catchError((error: HttpErrorResponse) => throwError(() => error)),
    );
  }

  public deleteCredential(
    partyId: number,
    credentialId: number,
    deleteFromBcProvider: boolean,
  ): Observable<CredentialDeleteResult> {
    return this.apiResource
      .delete<CredentialDeleteResult>(
        `${this.getResourcePath(partyId)}/credentials/${credentialId}`,
        {
          params: { deleteFromBcProvider },
        },
      )
      .pipe(
        catchError((error: HttpErrorResponse) => throwError(() => error)),
      );
  }

  public getPharmacies(params?: {
    search?: string;
    claimStatus?: string;
    page?: number;
    pageSize?: number;
  }): Observable<PagedPharmacyAdminList> {
    const queryParams: Record<string, string | number> = {
      page: params?.page ?? 1,
      pageSize: params?.pageSize ?? 25,
    };
    if (params?.search?.trim()) {
      queryParams.search = params.search.trim();
    }
    if (params?.claimStatus && params.claimStatus !== 'all') {
      queryParams.claimStatus = params.claimStatus;
    }

    return this.apiResource.get<PagedPharmacyAdminList>('/admin/pharmacies', {
      params: queryParams,
    });
  }

  public updatePharmacyLead(
    pharmacyId: number,
    newLeadPartyId: number,
  ): NoContent {
    return this.apiResource
      .put<void>(`/admin/pharmacies/${pharmacyId}/lead`, {
        newLeadPartyId,
      })
      .pipe(
        NoContentResponse,
        catchError((error: HttpErrorResponse) => throwError(() => error)),
      );
  }

  public syncPharmaciesJson(payload: {
    apply: boolean;
    pharmacies: PharmacySyncPayloadItem[];
  }): Observable<PharmacyJsonSyncResult> {
    return this.apiResource.post<PharmacyJsonSyncResult>(
      '/admin/pharmacies/sync',
      payload,
    );
  }

  public createPharmacy(payload: CreatePharmacyPayload): Observable<number> {
    return this.apiResource.post<number>('/pharmacies', payload);
  }

  public searchPharmacistManager(
    licenceNumber: string,
  ): Observable<{ partyId: number; fullName: string }> {
    return this.apiResource.get<{ partyId: number; fullName: string }>(
      '/pharmacies/manager-search',
      {
        params: { licenceNumber },
      },
    );
  }

  protected getResourcePath(partyId: number): string {
    return `/admin/parties/${partyId}`;
  }
}
