import { ClipboardModule } from '@angular/cdk/clipboard';
import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';

import { CredentialDeleteResult } from '../../../shared/resources/admin-resource.service';

@Component({
  selector: 'app-credential-delete-success-dialog',
  imports: [ClipboardModule, MatButtonModule, MatDialogModule, MatIconModule],
  template: `
    <h2 mat-dialog-title class="dialog-title">
      <mat-icon class="success-icon">check_circle</mat-icon>
      Credential Deleted
    </h2>
    <mat-dialog-content>
      <p class="summary">
        @if (data.deletedFromBcProvider) {
          The <strong>{{ data.identityProvider }}</strong> credential has been
          deleted from Party #{{ data.partyId }}, BC Provider Microsoft Entra
          ID, and Keycloak.
        } @else {
          The <strong>{{ data.identityProvider }}</strong> credential has been
          deleted from Party #{{ data.partyId }} in the OneHealthID database.
        }
      </p>

      <div class="details-card">
        <div class="detail-row">
          <span class="detail-label">credential.IdpId</span>
          <code class="detail-value">{{ data.idpId || 'N/A' }}</code>
        </div>
        <div class="detail-row">
          <span class="detail-label">credential.UserId</span>
          <code class="detail-value">{{ data.userId }}</code>
        </div>
      </div>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button
        mat-stroked-button
        type="button"
        [cdkCopyToClipboard]="copySummary"
        (cdkCopyToClipboardCopied)="onCopied()">
        <mat-icon>content_copy</mat-icon>
        {{ copied ? 'Copied!' : 'Copy IdpId & UserId' }}
      </button>
      <button mat-flat-button color="primary" type="button" mat-dialog-close>
        Close
      </button>
    </mat-dialog-actions>
  `,
  styles: [
    `
      .dialog-title {
        display: flex;
        align-items: center;
        gap: 0.5rem;
      }
      .success-icon {
        color: #2e7d32;
      }
      .summary {
        margin-top: 0;
        margin-bottom: 1rem;
      }
      .details-card {
        background: #f6f8fa;
        border: 1px solid #d0d7de;
        border-radius: 6px;
        padding: 0.75rem 1rem;
        display: flex;
        flex-direction: column;
        gap: 0.625rem;
      }
      .detail-row {
        display: flex;
        flex-direction: column;
        gap: 0.2rem;
      }
      .detail-label {
        font-size: 0.78rem;
        font-weight: 600;
        color: #57606a;
      }
      .detail-value {
        font-family: monospace;
        font-size: 0.9rem;
        word-break: break-all;
        color: #1f2328;
      }
    `,
  ],
})
export class CredentialDeleteSuccessDialogComponent {
  public readonly data = inject<CredentialDeleteResult>(MAT_DIALOG_DATA);
  public copied = false;

  public get copySummary(): string {
    return `${this.data.idpId}\t${this.data.userId}`;
  }

  public onCopied(): void {
    this.copied = true;
  }
}
