import { HttpErrorResponse } from '@angular/common/http';
import { Component, Inject, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogModule,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';

import {
  AdminResource,
  PartyLookupModel,
  PharmacyAdminItem,
} from '../../../shared/resources/admin-resource.service';

@Component({
  selector: 'app-change-lead-dialog',
  standalone: true,
  imports: [
    FormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
  ],
  template: `
    <h2 mat-dialog-title>
      {{ data.pharmacy.isClaimed ? 'Change Pharmacy Lead' : 'Assign Pharmacy Lead' }}
    </h2>
    <mat-dialog-content>
      <div class="pharmacy-summary">
        <div><strong>Pharmacy:</strong> {{ data.pharmacy.name }} ({{ data.pharmacy.pharmaCareCode }})</div>
        <div>
          <strong>Current Lead:</strong>
          @if (data.pharmacy.managerId) {
            Party #{{ data.pharmacy.managerId }} — {{ data.pharmacy.managerName || 'Unknown' }}
          } @else {
            Unclaimed
          }
        </div>
      </div>

      @if (data.pharmacy.isClaimed) {
        <p class="demote-notice">
          Assigning a new Lead will demote Party #{{ data.pharmacy.managerId }} to
          <strong>EndUser</strong> on this pharmacy and synchronize Keycloak &amp;
          BC Provider roles for both parties.
        </p>
      }

      <div class="lookup-row">
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="lookup-input">
          <mat-label>New Lead Party ID</mat-label>
          <input
            matInput
            type="number"
            min="1"
            [(ngModel)]="partyIdInput"
            (ngModelChange)="onPartyIdInputChange()"
            (keydown.enter)="lookupByPartyId()"
            placeholder="e.g. 1042" />
        </mat-form-field>
        <button
          mat-stroked-button
          color="primary"
          type="button"
          [disabled]="!partyIdInput || lookingUp"
          (click)="lookupByPartyId()">
          Lookup Party
        </button>
      </div>

      <div class="lookup-row secondary-lookup">
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="lookup-input">
          <mat-label>Or Find by Pharmacist Licence #</mat-label>
          <input
            matInput
            type="text"
            [(ngModel)]="licenceInput"
            (keydown.enter)="lookupByLicence()"
            placeholder="e.g. 12345" />
        </mat-form-field>
        <button
          mat-stroked-button
          type="button"
          [disabled]="!licenceInput.trim() || lookingUp"
          (click)="lookupByLicence()">
          Search Licence
        </button>
      </div>

      @if (lookupError) {
        <div class="alert error">{{ lookupError }}</div>
      }

      @if (lookedUpParty) {
        <div
          class="party-card"
          [class.eligible]="lookedUpParty.isPharmacistInGoodStanding"
          [class.ineligible]="!lookedUpParty.isPharmacistInGoodStanding">
          <div><strong>Party #{{ lookedUpParty.id }}:</strong> {{ lookedUpParty.fullName }}</div>
          @if (lookedUpParty.email) {
            <div><strong>Email:</strong> {{ lookedUpParty.email }}</div>
          }
          @if (lookedUpParty.licenceNumber) {
            <div><strong>Licence #:</strong> {{ lookedUpParty.licenceNumber }}</div>
          }
          <div class="standing-row">
            @if (lookedUpParty.isPharmacistInGoodStanding) {
              <mat-icon class="ok-icon">check_circle</mat-icon>
              <span>Pharmacist in Good Standing (PLR)</span>
            } @else {
              <mat-icon class="bad-icon">error</mat-icon>
              <span>Not a Pharmacist in good standing in PLR — cannot be assigned as Lead.</span>
            }
          </div>
          @if (lookedUpParty.id === data.pharmacy.managerId) {
            <div class="already-lead">This party is already the Lead of this pharmacy.</div>
          }
        </div>
      }

      @if (saveError) {
        <div class="alert error">{{ saveError }}</div>
      }
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      <button mat-button type="button" [disabled]="saving" (click)="dialogRef.close(false)">
        Cancel
      </button>
      <button
        mat-flat-button
        color="primary"
        type="button"
        [disabled]="!canConfirm"
        (click)="onConfirm()">
        {{ saving ? 'Saving...' : 'Confirm Lead Assignment' }}
      </button>
    </mat-dialog-actions>
  `,
  styles: [
    `
      .pharmacy-summary {
        padding: 0.75rem 1rem;
        background: #f4f6f8;
        border-radius: 4px;
        margin-bottom: 0.75rem;
        line-height: 1.6;
      }
      .demote-notice {
        font-size: 0.9rem;
        color: #486581;
        margin: 0 0 1rem;
      }
      .lookup-row {
        display: flex;
        gap: 0.75rem;
        align-items: center;
        margin-bottom: 0.75rem;
      }
      .lookup-input {
        flex: 1;
      }
      .party-card {
        margin-top: 0.75rem;
        padding: 0.85rem 1rem;
        border-radius: 4px;
        line-height: 1.6;
        border: 1px solid #cbd2d9;
      }
      .party-card.eligible {
        background: #edf7ed;
        border-color: #81c784;
      }
      .party-card.ineligible {
        background: #fdeded;
        border-color: #e57373;
      }
      .standing-row {
        display: flex;
        align-items: center;
        gap: 0.4rem;
        margin-top: 0.25rem;
        font-weight: 500;
      }
      .ok-icon {
        color: #2e7d32;
      }
      .bad-icon {
        color: #c62828;
      }
      .already-lead {
        margin-top: 0.25rem;
        color: #b26a00;
        font-size: 0.9rem;
      }
      .alert.error {
        margin-top: 0.75rem;
        padding: 0.65rem 0.85rem;
        background: #fdeded;
        color: #b71c1c;
        border-radius: 4px;
      }
    `,
  ],
})
export class ChangeLeadDialogComponent {
  private readonly adminResource = inject(AdminResource);
  public readonly dialogRef = inject(MatDialogRef<ChangeLeadDialogComponent>);

  public partyIdInput: number | null = null;
  public licenceInput = '';
  public lookedUpParty: PartyLookupModel | null = null;
  public lookingUp = false;
  public saving = false;
  public lookupError: string | null = null;
  public saveError: string | null = null;

  public constructor(
    @Inject(MAT_DIALOG_DATA) public data: { pharmacy: PharmacyAdminItem },
  ) {}

  public get canConfirm(): boolean {
    return (
      !this.saving &&
      !!this.lookedUpParty &&
      this.lookedUpParty.isPharmacistInGoodStanding &&
      this.lookedUpParty.id !== this.data.pharmacy.managerId
    );
  }

  public onPartyIdInputChange(): void {
    this.lookedUpParty = null;
    this.lookupError = null;
    this.saveError = null;
  }

  public lookupByPartyId(): void {
    if (!this.partyIdInput || this.partyIdInput <= 0) {
      return;
    }
    this.lookingUp = true;
    this.lookupError = null;
    this.saveError = null;
    this.lookedUpParty = null;

    this.adminResource.lookupParty(this.partyIdInput).subscribe({
      next: (party) => {
        this.lookingUp = false;
        this.lookedUpParty = party;
      },
      error: (err: HttpErrorResponse) => {
        this.lookingUp = false;
        this.lookupError =
          err.status === 404
            ? `No Party found with ID #${this.partyIdInput}.`
            : 'Error looking up Party.';
      },
    });
  }

  public lookupByLicence(): void {
    const licence = this.licenceInput.trim();
    if (!licence) {
      return;
    }
    this.lookingUp = true;
    this.lookupError = null;
    this.saveError = null;
    this.lookedUpParty = null;

    this.adminResource.searchPharmacistManager(licence).subscribe({
      next: (match) => {
        this.partyIdInput = match.partyId;
        this.lookupByPartyId();
      },
      error: (err: HttpErrorResponse) => {
        this.lookingUp = false;
        this.lookupError =
          err.status === 404
            ? `No Pharmacist Party found with licence '${licence}'.`
            : 'Error searching Pharmacist licence.';
      },
    });
  }

  public onConfirm(): void {
    if (!this.lookedUpParty) {
      return;
    }
    this.saving = true;
    this.saveError = null;

    this.adminResource
      .updatePharmacyLead(this.data.pharmacy.id, this.lookedUpParty.id)
      .subscribe({
        next: () => {
          this.saving = false;
          this.dialogRef.close(true);
        },
        error: (err: HttpErrorResponse) => {
          this.saving = false;
          this.saveError =
            typeof err.error === 'string' && err.error
              ? err.error
              : err.error?.detail || 'Failed to update pharmacy Lead.';
        },
      });
  }
}
