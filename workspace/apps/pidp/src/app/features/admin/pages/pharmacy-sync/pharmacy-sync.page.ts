import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';

import { PageComponent, PageHeaderComponent } from '@bcgov/shared/ui';

import { AdminRoutes } from '../../admin.routes';
import {
  AdminResource,
  PharmacyJsonSyncResult,
  PharmacySyncItemResult,
  PharmacySyncPayloadItem,
} from '../../shared/resources/admin-resource.service';

@Component({
  selector: 'app-pharmacy-sync',
  standalone: true,
  imports: [
    FormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatSelectModule,
    MatSnackBarModule,
    MatTableModule,
    PageComponent,
    PageHeaderComponent,
    RouterLink,
  ],
  templateUrl: './pharmacy-sync.page.html',
  styleUrl: './pharmacy-sync.page.scss',
})
export class PharmacySyncPage {
  private readonly adminResource = inject(AdminResource);
  private readonly snackBar = inject(MatSnackBar);

  public pharmaciesRoute = AdminRoutes.routePath(AdminRoutes.PHARMACIES);
  public jsonText = '';
  public parseError: string | null = null;
  public parsedPayload: PharmacySyncPayloadItem[] = [];
  public syncResult: PharmacyJsonSyncResult | null = null;
  public statusFilter = 'all';
  public processing = false;

  public displayedColumns = [
    'pharmaCareCode',
    'name',
    'status',
    'claimed',
    'details',
  ];

  public get filteredItems(): PharmacySyncItemResult[] {
    if (!this.syncResult) {
      return [];
    }
    if (this.statusFilter === 'all') {
      return this.syncResult.items;
    }
    return this.syncResult.items.filter((item) => item.status === this.statusFilter);
  }

  public get canApply(): boolean {
    return (
      !this.processing &&
      !!this.syncResult &&
      !this.syncResult.applied &&
      (this.syncResult.createCount > 0 || this.syncResult.updateCount > 0)
    );
  }

  public onJsonChanged(): void {
    this.syncResult = null;
    this.parseError = null;
  }

  public loadSampleJson(): void {
    this.jsonText = JSON.stringify(
      [
        {
          pharmaCareCode: 'BC00000123',
          name: 'Example Community Pharmacy #101',
          address: '123 Main St, Victoria, BC V8W 1A1',
        },
        {
          pharmaCareCode: 'BC00000124',
          name: 'Full Details Pharmacy #102',
          address: '456 Yates St, Victoria, BC V8W 1K8',
          email: 'manager@examplepharmacy.ca',
          phone: '(250) 555-0100',
          fax: '(250) 555-0101',
        },
      ],
      null,
      2,
    );
    this.onJsonChanged();
  }

  public onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) {
      return;
    }

    const reader = new FileReader();
    reader.onload = (): void => {
      this.jsonText = String(reader.result ?? '');
      this.onJsonChanged();
    };
    reader.readAsText(file);
  }

  public onPreview(): void {
    const items = this.tryParsePayload();
    if (!items) {
      return;
    }
    this.runSync(items, false);
  }

  public onApply(): void {
    if (!this.canApply || this.parsedPayload.length === 0) {
      return;
    }
    this.runSync(this.parsedPayload, true);
  }

  private tryParsePayload(): PharmacySyncPayloadItem[] | null {
    this.parseError = null;

    if (!this.jsonText.trim()) {
      this.parseError = 'Please paste a JSON payload or upload a .json file.';
      return null;
    }

    try {
      const parsed = JSON.parse(this.jsonText);
      const rawArray: Record<string, unknown>[] | null = Array.isArray(parsed)
        ? parsed
        : Array.isArray(parsed?.pharmacies)
          ? parsed.pharmacies
          : null;

      if (!rawArray || rawArray.length === 0) {
        this.parseError =
          'JSON must be a non-empty array of pharmacy objects (or an object with a "pharmacies" array).';
        return null;
      }

      const normalized: PharmacySyncPayloadItem[] = rawArray.map((entry) => {
        const item: PharmacySyncPayloadItem = {
          pharmaCareCode: this.readField(entry, [
            'pharmaCareCode',
            'pharmacareCode',
            'PharmaCareCode',
            'PharmacareCode',
            'code',
            'Code',
          ]),
          name: this.readField(entry, [
            'name',
            'Name',
            'pharmacyName',
            'PharmacyName',
          ]),
          address: this.readField(entry, ['address', 'Address']),
        };

        const email = this.readOptionalField(entry, ['email', 'Email']);
        const phone = this.readOptionalField(entry, [
          'phone',
          'Phone',
          'phoneNumber',
          'PhoneNumber',
        ]);
        const fax = this.readOptionalField(entry, [
          'fax',
          'Fax',
          'faxNumber',
          'FaxNumber',
        ]);

        if (email !== undefined) {
          item.email = email;
        }
        if (phone !== undefined) {
          item.phone = phone;
        }
        if (fax !== undefined) {
          item.fax = fax;
        }

        return item;
      });

      this.parsedPayload = normalized;
      return normalized;
    } catch (e) {
      this.parseError = `Invalid JSON syntax: ${(e as Error).message}`;
      return null;
    }
  }

  private readField(obj: Record<string, unknown>, keys: string[]): string {
    for (const key of keys) {
      const val = obj?.[key];
      if (val !== undefined && val !== null) {
        return String(val);
      }
    }
    return '';
  }

  private readOptionalField(
    obj: Record<string, unknown>,
    keys: string[],
  ): string | undefined {
    for (const key of keys) {
      const val = obj?.[key];
      if (val !== undefined && val !== null) {
        const str = String(val).trim();
        return str !== '' ? str : undefined;
      }
    }
    return undefined;
  }

  private runSync(items: PharmacySyncPayloadItem[], apply: boolean): void {
    this.processing = true;
    this.statusFilter = 'all';

    this.adminResource
      .syncPharmaciesJson({
        apply,
        pharmacies: items,
      })
      .subscribe({
        next: (result) => {
          this.processing = false;
          this.syncResult = result;
          const message = apply
            ? `Sync applied: ${result.createCount} created, ${result.updateCount} updated.`
            : `Preview complete: ${result.createCount} to create, ${result.updateCount} to update, ${result.unchangedCount} unchanged, ${result.invalidCount} invalid.`;
          this.snackBar.open(message, 'Close', { duration: 5000 });
        },
        error: (err: HttpErrorResponse) => {
          this.processing = false;
          const msg =
            typeof err.error === 'string' && err.error
              ? err.error
              : err.error?.detail || 'Error running pharmacy JSON sync.';
          this.parseError = msg;
        },
      });
  }
}
