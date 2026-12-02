import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  FormsModule,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';

import { EMPTY, catchError } from 'rxjs';

import { PageComponent, PageHeaderComponent } from '@bcgov/shared/ui';

import { PharmacyFormComponent } from '@app/features/access/pages/immsbc/pharmacy-form.component';

import { AdminRoutes } from '../../admin.routes';
import {
  AdminResource,
  PartyLookupModel,
} from '../../shared/resources/admin-resource.service';

@Component({
  selector: 'app-admin-create-pharmacy',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatSnackBarModule,
    PageComponent,
    PageHeaderComponent,
    PharmacyFormComponent,
    RouterLink,
  ],
  templateUrl: './admin-create-pharmacy.page.html',
  styleUrl: './admin-create-pharmacy.page.scss',
})
export class AdminCreatePharmacyPage implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly adminResource = inject(AdminResource);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly cdr = inject(ChangeDetectorRef);

  public pharmaciesRoute = AdminRoutes.routePath(AdminRoutes.PHARMACIES);
  public form!: FormGroup;

  public partyIdLookupInput: number | null = null;
  public selectedManager: PartyLookupModel | null = null;
  public lastSearchedLicence: string | null = null;
  public submitting = false;

  public ngOnInit(): void {
    this.form = this.fb.group({
      name: ['', Validators.required],
      address: ['', Validators.required],
      phone: [''],
      fax: [''],
      email: ['', [Validators.required, Validators.email]],
      pharmaCareCode: [
        '',
        [
          Validators.required,
          Validators.minLength(10),
          Validators.maxLength(10),
          Validators.pattern(/^BC/i),
        ],
      ],
      managerLicenceNumber: [''],
      managerId: [null as number | null],
    });
  }

  public searchManagerByLicence(): void {
    const licenceNumber = this.form.get('managerLicenceNumber')?.value?.trim();
    if (!licenceNumber) {
      return;
    }

    this.lastSearchedLicence = licenceNumber;
    this.clearManager();

    this.adminResource.searchPharmacistManager(licenceNumber).subscribe({
      next: (result) => {
        this.partyIdLookupInput = result.partyId;
        this.lookupManagerByPartyId(result.partyId);
      },
      error: (err: HttpErrorResponse) => {
        const msg =
          err.status === 404
            ? 'Pharmacist licence not found in OneHealthID.'
            : 'An error occurred during licence search.';
        this.snackBar.open(msg, 'Close', { duration: 4000 });
        this.cdr.detectChanges();
      },
    });
  }

  public lookupManagerByPartyId(explicitPartyId?: number): void {
    const targetId = explicitPartyId ?? this.partyIdLookupInput;
    if (!targetId || targetId <= 0) {
      return;
    }

    this.clearManager();

    this.adminResource.lookupParty(targetId).subscribe({
      next: (party) => {
        this.selectedManager = party;
        if (party.isPharmacistInGoodStanding) {
          this.form.get('managerId')?.setValue(party.id);
        } else {
          this.form.get('managerId')?.setValue(null);
        }
        this.cdr.detectChanges();
      },
      error: (err: HttpErrorResponse) => {
        const msg =
          err.status === 404
            ? `Party #${targetId} was not found.`
            : 'An error occurred looking up Party ID.';
        this.snackBar.open(msg, 'Close', { duration: 4000 });
        this.cdr.detectChanges();
      },
    });
  }

  public clearManager(): void {
    this.selectedManager = null;
    this.form.get('managerId')?.setValue(null);
  }

  public onSubmit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    if (this.selectedManager && !this.selectedManager.isPharmacistInGoodStanding) {
      this.snackBar.open(
        'Selected Party is not a Pharmacist in good standing. Clear the manager selection to create an unclaimed pharmacy, or choose an eligible Pharmacist.',
        'Close',
        { duration: 6000 },
      );
      return;
    }

    this.submitting = true;
    const raw = this.form.value;

    this.adminResource
      .createPharmacy({
        name: raw.name,
        address: raw.address,
        phone: raw.phone ?? '',
        fax: raw.fax ?? '',
        email: raw.email,
        pharmaCareCode: String(raw.pharmaCareCode).toUpperCase(),
        managerId: raw.managerId ?? null,
      })
      .pipe(
        catchError((err: HttpErrorResponse) => {
          this.submitting = false;
          const message =
            typeof err.error === 'string' && err.error
              ? err.error
              : err.error?.detail ||
                'An error occurred while creating the pharmacy.';
          this.snackBar.open(message, 'Close', { duration: 8000 });
          this.cdr.detectChanges();
          return EMPTY;
        }),
      )
      .subscribe(() => {
        this.submitting = false;
        this.snackBar.open('Pharmacy created successfully!', 'Close', {
          duration: 3000,
        });
        this.router.navigate([this.pharmaciesRoute]);
      });
  }
}
