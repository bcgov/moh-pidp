import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { EMPTY, catchError } from 'rxjs';

import { PageComponent, PageHeaderComponent } from '@bcgov/shared/ui';

import { AdminRoutes } from '../../admin.routes';
import {
  AdminResource,
  PartyLookupModel,
  PharmacyAdminItem,
} from '../../shared/resources/admin-resource.service';
import { ChangeLeadDialogComponent } from './components/change-lead-dialog.component';

@Component({
  selector: 'app-pharmacies-admin',
  standalone: true,
  templateUrl: './pharmacies-admin.page.html',
  styleUrls: ['./pharmacies-admin.page.scss'],
  imports: [
    FormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatSnackBarModule,
    MatTableModule,
    PageComponent,
    PageHeaderComponent,
    RouterLink,
  ],
})
export class PharmaciesAdminPage implements OnInit {
  private readonly adminResource = inject(AdminResource);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  public title: string;
  public createPharmacyRoute = AdminRoutes.routePath(AdminRoutes.CREATE_PHARMACY);
  public syncPharmaciesRoute = AdminRoutes.routePath(AdminRoutes.SYNC_PHARMACIES);

  public dataSource = new MatTableDataSource<PharmacyAdminItem>([]);
  public displayedColumns: string[] = [
    'pharmaCareCode',
    'name',
    'status',
    'manager',
    'staffCount',
    'actions',
  ];

  public searchQuery = '';
  public claimStatusFilter: 'all' | 'claimed' | 'unclaimed' = 'all';
  public totalCount = 0;
  public claimedCount = 0;
  public unclaimedCount = 0;
  public pageIndex = 0;
  public pageSize = 25;
  public loading = false;

  public quickLookupPartyId: number | null = null;
  public quickLookupResult: PartyLookupModel | null = null;
  public quickLookupError: string | null = null;

  public constructor() {
    const route = inject(ActivatedRoute);
    this.title = route.snapshot.data.title ?? 'OneHealthID Service';
  }

  public ngOnInit(): void {
    this.loadPharmacies();
  }

  public onFilter(): void {
    this.pageIndex = 0;
    this.loadPharmacies();
  }

  public onClearFilter(): void {
    this.searchQuery = '';
    this.claimStatusFilter = 'all';
    this.pageIndex = 0;
    this.loadPharmacies();
  }

  public onPageChange(event: PageEvent): void {
    this.pageIndex = event.pageIndex;
    this.pageSize = event.pageSize;
    this.loadPharmacies();
  }

  public onQuickPartyLookup(): void {
    if (!this.quickLookupPartyId || this.quickLookupPartyId <= 0) {
      return;
    }
    this.quickLookupResult = null;
    this.quickLookupError = null;

    this.adminResource.lookupParty(this.quickLookupPartyId).subscribe({
      next: (party) => {
        this.quickLookupResult = party;
      },
      error: () => {
        this.quickLookupError = `Party #${this.quickLookupPartyId} not found.`;
      },
    });
  }

  public onOpenChangeLead(pharmacy: PharmacyAdminItem): void {
    this.dialog
      .open(ChangeLeadDialogComponent, {
        width: '540px',
        data: { pharmacy },
      })
      .afterClosed()
      .subscribe((updated: boolean) => {
        if (updated) {
          this.snackBar.open(
            `Updated Lead for ${pharmacy.name} (${pharmacy.pharmaCareCode}).`,
            'Close',
            { duration: 4000 },
          );
          this.loadPharmacies();
        }
      });
  }

  private loadPharmacies(): void {
    this.loading = true;
    this.adminResource
      .getPharmacies({
        search: this.searchQuery,
        claimStatus: this.claimStatusFilter,
        page: this.pageIndex + 1,
        pageSize: this.pageSize,
      })
      .pipe(
        catchError(() => {
          this.loading = false;
          this.snackBar.open('Failed to load pharmacies.', 'Close', {
            duration: 5000,
          });
          return EMPTY;
        }),
      )
      .subscribe((res) => {
        this.loading = false;
        this.dataSource.data = res.items;
        this.totalCount = res.totalCount;
        this.claimedCount = res.claimedCount;
        this.unclaimedCount = res.unclaimedCount;
      });
  }
}
