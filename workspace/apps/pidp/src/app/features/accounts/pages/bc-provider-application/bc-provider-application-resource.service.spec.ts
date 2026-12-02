/* eslint-disable @typescript-eslint/no-explicit-any */
import { TestBed } from '@angular/core/testing';

import { of } from 'rxjs';

import { Spy, provideAutoSpy } from 'jest-auto-spies';

import { ApiHttpClient } from '@app/core/resources/api-http-client.service';
import { PortalResource } from '@app/features/portal/portal-resource.service';

import { BcProviderApplicationResource } from './bc-provider-application-resource.service';

describe('BcProviderApplicationResource', () => {
  let service: BcProviderApplicationResource;
  let apiHttpClientSpy: Spy<ApiHttpClient>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        BcProviderApplicationResource,
        provideAutoSpy(ApiHttpClient),
        provideAutoSpy(PortalResource),
      ],
    });

    service = TestBed.inject(BcProviderApplicationResource);
    apiHttpClientSpy = TestBed.inject<any>(ApiHttpClient);
  });

  it('sends No-Retry header when creating a BCProvider account', (done) => {
    apiHttpClientSpy.post.mockReturnValue(of('dane.watson@bcprovider.ca'));

    service.createBcProviderAccount(42, 'Str0ngP@ss!').subscribe((upn) => {
      expect(upn).toBe('dane.watson@bcprovider.ca');
      expect(apiHttpClientSpy.post).toHaveBeenCalledWith(
        'parties/42/credentials/bc-provider',
        { password: 'Str0ngP@ss!' },
        { headers: { 'No-Retry': 'true' } },
      );
      done();
    });
  });
});
