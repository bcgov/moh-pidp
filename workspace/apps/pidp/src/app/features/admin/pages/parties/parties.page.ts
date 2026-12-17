import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { ActivatedRoute } from '@angular/router';

import { EMPTY, catchError, exhaustMap, tap } from 'rxjs';

import {
  ConfirmDialogComponent,
  DialogOptions,
  HtmlComponent,
  PageComponent,
  PageHeaderComponent,
} from '@bcgov/shared/ui';

import { APP_CONFIG, AppConfig } from '@app/app.config';
import { IdentityProvider } from '@app/features/auth/enums/identity-provider.enum';

import { EnvironmentName } from '../../../../../environments/environment.model';
import { LookupCodePipe } from '../../../../modules/lookup/lookup-code.pipe';
import {
  AdminResource,
  CredentialDeleteResult,
  PartyCredentialItem,
  PartyList,
} from '../../shared/resources/admin-resource.service';
import { CredentialDeleteSuccessDialogComponent } from './components/credential-delete-success-dialog.component';
import { UnlinkConfirmDialogComponent } from './components/unlink-confirm-dialog.component';

@Component({
  selector: 'app-parties',
  templateUrl: './parties.page.html',
  styleUrls: ['./parties.page.scss'],
  imports: [
    FormsModule,
    LookupCodePipe,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatPaginatorModule,
    MatSnackBarModule,
    MatTableModule,
    PageComponent,
    PageHeaderComponent,
  ],
})
export class PartiesPage implements OnInit {
  private readonly config = inject<AppConfig>(APP_CONFIG);
  private readonly adminResource = inject(AdminResource);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  public title: string;
  public dataSource: MatTableDataSource<PartyList>;
  public displayedColumns: string[] = [
    'id',
    'providerName',
    'email',
    'providerCollegeCode',
    'saEforms',
    'credentials',
    'delete',
  ];
  public environment: string;
  public production: string;
  public IdentityProvider = IdentityProvider;

  public searchQuery = '';
  public appliedSearch = '';
  public totalCount = 0;
  public pageIndex = 0;
  public pageSize = 25;
  public loading = false;
  public hasSearched = false;

  public constructor() {
    const route = inject(ActivatedRoute);

    this.title = route.snapshot.data.title;
    this.dataSource = new MatTableDataSource();
    this.environment = this.config.environmentName;
    this.production = EnvironmentName.PRODUCTION;

    if (this.isProduction) {
      this.displayedColumns = this.displayedColumns.filter(
        (c) => c !== 'delete',
      );
    }
  }

  public get isProduction(): boolean {
    return this.environment === this.production;
  }

  public canUnlinkCredential(cred: PartyCredentialItem): boolean {
    if (!this.isProduction) {
      return true;
    }
    return cred.identityProvider === IdentityProvider.BC_PROVIDER;
  }

  public onSearch(): void {
    this.appliedSearch = this.searchQuery.trim();
    this.pageIndex = 0;
    this.hasSearched = true;
    this.getParties();
  }

  public onClearSearch(): void {
    this.searchQuery = '';
    this.appliedSearch = '';
    this.pageIndex = 0;
    if (this.isProduction) {
      this.hasSearched = false;
      this.dataSource.data = [];
      this.totalCount = 0;
    } else {
      this.getParties();
    }
  }

  public onPageChange(event: PageEvent): void {
    this.pageIndex = event.pageIndex;
    this.pageSize = event.pageSize;
    this.getParties();
  }

  public onDeleteParty(partyId: number): void {
    this.adminResource
      .deleteParty(partyId)
      .pipe(
        tap(() => {
          this.snackBar.open(`Party #${partyId} deleted.`, 'Close', {
            duration: 3000,
          });
          this.getParties();
        }),
        catchError(() => {
          this.snackBar.open('Failed to delete party.', 'Close', {
            duration: 5000,
          });
          return EMPTY;
        }),
      )
      .subscribe();
  }

  public onUnlinkCredential(partyId: number, credential: PartyCredentialItem): void {
    if (credential.identityProvider === IdentityProvider.BC_PROVIDER) {
      const data: DialogOptions = {
        title: 'Delete BC Provider Credential',
        component: UnlinkConfirmDialogComponent,
        data: {
          message: `Are you sure you want to remove the BC Provider credential (${credential.idpId ?? 'no UPN'}) from Party #${partyId}?`,
        },
      };
      this.dialog
        .open(ConfirmDialogComponent, { data })
        .afterClosed()
        .pipe(
          exhaustMap((result) => {
            if (result) {
              const deleteFromBcProvider = !!result.output?.deleteFromBcProvider;
              return this.adminResource.deleteCredential(
                partyId,
                credential.id,
                deleteFromBcProvider,
              );
            }
            return EMPTY;
          }),
          tap((deletedCredential) => {
            this.getParties();
            this.openCredentialDeletedDialog(deletedCredential);
          }),
          catchError(() => {
            this.snackBar.open(
              'Failed to remove BC Provider credential.',
              'Close',
              { duration: 6000 },
            );
            return EMPTY;
          }),
        )
        .subscribe();
    } else {
      const data: DialogOptions = {
        title: 'Disconnect Credential',
        component: HtmlComponent,
        data: {
          content: `Are you sure you want to disconnect the ${credential.identityProvider} credential?`,
        },
      };
      this.dialog
        .open(ConfirmDialogComponent, { data })
        .afterClosed()
        .pipe(
          exhaustMap((result) =>
            result
              ? this.adminResource.deleteCredential(partyId, credential.id, false)
              : EMPTY,
          ),
          tap((deletedCredential) => {
            this.getParties();
            this.openCredentialDeletedDialog(deletedCredential);
          }),
          catchError(() => {
            this.snackBar.open('Failed to remove credential.', 'Close', {
              duration: 5000,
            });
            return EMPTY;
          }),
        )
        .subscribe();
    }
  }

  public onDeleteParties(): void {
    const data: DialogOptions = {
      title: 'Delete all parties',
      component: HtmlComponent,
      data: {
        content: 'You are about to delete all parties. Continue?',
      },
    };
    this.dialog
      .open(ConfirmDialogComponent, { data })
      .afterClosed()
      .pipe(
        exhaustMap((result) =>
          result ? this.adminResource.deleteParties() : EMPTY,
        ),
        tap(() => this.getParties()),
      )
      .subscribe();
  }

  public ngOnInit(): void {
    if (!this.isProduction) {
      this.hasSearched = true;
      this.getParties();
    }
  }

  private getParties(): void {
    if (this.isProduction && !this.appliedSearch) {
      this.dataSource.data = [];
      this.totalCount = 0;
      return;
    }

    this.loading = true;
    this.adminResource
      .getParties({
        search: this.appliedSearch,
        page: this.pageIndex + 1,
        pageSize: this.pageSize,
      })
      .pipe(
        catchError(() => {
          this.loading = false;
          this.snackBar.open('Error loading parties.', 'Close', {
            duration: 5000,
          });
          return EMPTY;
        }),
      )
      .subscribe((result) => {
        this.loading = false;
        this.dataSource.data = result.items;
        this.totalCount = result.totalCount;
      });
  }

  private openCredentialDeletedDialog(result: CredentialDeleteResult): void {
    this.dialog.open(CredentialDeleteSuccessDialogComponent, {
      width: '520px',
      data: result,
    });
  }
}
