import { Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatCheckboxModule } from '@angular/material/checkbox';

import { IDialogContent } from '@bcgov/shared/ui';

@Component({
  selector: 'app-unlink-confirm-dialog',
  template: `
    <p>{{ data.message }}</p>
    <mat-checkbox [(ngModel)]="deleteFromBcProvider" (change)="onChange()">
      Also delete the user account from BC Provider Microsoft Entra ID and Keycloak
    </mat-checkbox>
    <small class="hint">
      Leave unchecked to remove the credential link from the OneHealthID database only (matching CredentialDeletionService).
    </small>
  `,
  styles: [
    `
      mat-checkbox {
        margin-top: 1rem;
        display: block;
      }
      .hint {
        display: block;
        margin-top: 0.5rem;
        color: #666;
      }
    `,
  ],
  imports: [MatCheckboxModule, FormsModule],
})
export class UnlinkConfirmDialogComponent implements IDialogContent {
  @Input() public data!: { message: string };
  @Output() public output = new EventEmitter<{ deleteFromBcProvider: boolean }>();

  public deleteFromBcProvider = false;

  public onChange(): void {
    this.output.emit({ deleteFromBcProvider: this.deleteFromBcProvider });
  }
}
