# Endorsement & Pharmacy Access Review Reminder Service

This service is a standalone .NET console app that performs scheduled reminder and expiry maintenance tasks for OneHealthID.
It runs once when triggered by the OpenShift daily cron job and then exits.

## What it does

On startup, the hosted service executes the following in order:

1. **Send 7-day endorsement reminder emails** for endorsement requests in `Created`, `Received`, or `Approved` status once an endorsement request reaches 7 days and has yet to be completed.
2. **Expire old endorsement requests** by marking incomplete requests as `Expired` when they have been inactive for over 30 days.
3. **Send 30-day pharmacy ImmsBC access review reminder emails** (one consolidated email per pharmacy to the pharmacy contact email and active Leads) when one or more staff members at a pharmacy are 30 days away from their effective end date.

## Notes

- This service is intended for scheduled execution, not as a long-running API.
