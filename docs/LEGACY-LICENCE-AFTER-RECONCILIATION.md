# Legacy licence database reconciliation (updated 2026-10-14)

## Latest verified result

Six reviewed correction packages have been applied to local `BarakeitAlkheirAfter`, each after a checksum-verified backup. Relative to the original After snapshot, they change **163 receipt rows: 162 links, three amounts and 65 billing dates**, plus **864 installment periods** and **three unpaid-to-paid flags**. These field counts overlap. The receipt-amount change remains a net decrease of 5 from the previously authorized installment-authoritative corrections. Actual cash payment dates, vouchers, business audit fields and rental headers are preserved.

All 26,910 current installment periods are exact calendar months. Rentals 39 and 52 remain fully paid (108/108 and 158/158). Rental 83's four misplaced periods and five receipt allocations are repaired. The user-approved rental-232 sequence now covers July 2021 through November 2026; that rental has 119 paid installments and one unpaid installment, December 2026.

This is a correction of the supplied local catalog, not confirmation of deployment to the client's machine. B4 remains unchanged; all 59 client-added and both client-edited receipts are preserved. Historical review exports (90, then 83, then 77 receipts) describe their own audit times and must not be treated as the final queue.

The independent final audit found **71 receipt exceptions across 18 rentals**, plus two related rental-75 receipts needed to review their shared allocations. **28 already-paid installments have missing receipt evidence**; their paid flags remain protected. No current unpaid installment has a same-rental receipt by stored link or billing month. This is not a declaration that every historical allocation is reconciled.

## Scope and findings

The user supplied `BarakeitAlkheirB4` as the reference before migrations and `BarakeitAlkheirAfter` as the current client dataset with subsequent payments. Live inspection confirmed that **both still have the legacy three-table structure**, without migration history or integrated installment receipt columns. This task did not run application startup, EF migrations, schema changes, or database restores.

Comparison of `RentLicenses`, `RentLicensesDetails`, and `RentLicensesPayment` found:

| Change from B4 to After before repair | Count |
| --- | ---: |
| New agreements | 2 |
| Existing agreements changed | 4 |
| New installment rows | 33 |
| Removed installment rows | 4 |
| New receipts | 59 |
| Existing receipts changed | 2 |
| Previously paid installments, still paid and completely unchanged | 25,326 |
| Additional installments marked paid | 59 |

The removed installments belong to a shortened/closed agreement; other differences include a rate change and ordinary client edits. Restoring B4 over After would discard legitimate work. The receipt repair preserved these differences; the subsequent calendar phase changed only the explicitly reviewed installment dates described below.

## Receipt correction applied on 2026-10-13

The correction was applied to `BarakeitAlkheirAfter` in three separately backed-up transactions:

| Phase | Receipt rows | Link changes | Amount changes | Billing-date changes |
| --- | ---: | ---: | ---: | ---: |
| Unique historical rental/month/amount matches | 73 | 73 | 0 | 0 |
| User instruction to use installment amounts | 2 | 1 | 2 | 0 |
| User-confirmed August billing month and dependent allocations | 18 | 18 | 1 | 1 |
| Total | 93 | 92 | 3 | 1 |

The three amount corrections have a combined decrease of 5 in recorded receipt amounts. They use the already-paid installment amounts, as explicitly instructed by the user. The billing-month correction was explicitly confirmed by the user; it was not inferred from detail IDs or receipt sequence. Actual payment dates, vouchers, audit fields, agreements, schedules, and paid flags remain unchanged. All three B4 tables remain unchanged, along with all 59 new receipts and both receipts previously edited by the client.

Selection rules:

- The entire receipt row and destination installment must equal their B4 counterparts. New or edited client rows are excluded.
- Match rental identity and `rentLicPay_ForDate` billing year/month. The default policy requires an exact positive amount; the explicitly selected installment-authoritative policy uses the paid installment's amount and excludes null or nonpositive original receipts. The installment's existing day-10 billing cutoff remains in effect; the actual cash receipt date does not select the billing period.
- A user-confirmed month correction participates in uniqueness and allocation checks before planning the complete transaction. Its original day/time is preserved, with normal calendar month-end clamping. Every explicit correction must pass all safeguards; an unsafe one rejects the entire plan.
- Require one receipt and one installment for the rental/month before filtering, and require the destination to be already paid. Rental customer/licence/shop identity must still agree with B4.
- Evaluate the entire final set of links. Reject collisions with any stationary receipt, including receipts belonging to another rental, and repeat until all dependent chains are safe.
- Simulate the older receipt-based reports. Reject moves that increase any existing outstanding balance, including partial balances, and re-evaluate dependent chains. A correction must not make another paid period appear unpaid.

After those three corrections, the historical review queue contained **90 receipt records**: 38 had duplicate billing-month receipts, 38 were blocked by allocation conflicts or dependent report-balance risks, four had duplicate installment months, nine had no matching installment month, and one needed an amount-and-link correction blocked by a duplicate-month chain. These counts describe receipt records, not distinct clients or duplicate cash collections. No remaining billing date was guessed, and no receipt was deleted or fabricated.

All five historical periods reported by the user now have correct receipt links, including the February 2022 case released by the confirmed August correction. The reported 2026 periods were not changed without supporting receipt evidence. Client report rendering and the installed client executable were not exercised.

## Calendar correction applied on 2026-10-14

The user instructed that `rentLicPay_ForDate` determines the paid calendar month, authorized correcting irregular installment periods, and explicitly chose the month of `rd_fromDate` for rentals without receipts.

| Date-only group | Rows | Result |
| --- | ---: | --- |
| Receipt-backed paid periods | 419 | First/last day of the receipt's `rentLicPay_ForDate` month |
| Future unpaid continuation | 11 | Consecutive months after the final receipt month; remain unpaid |
| No-receipt rentals 57, 113, 114 and 332 | 430 | First/last day of the existing `rd_fromDate` month; zero charges and unpaid flags preserved |
| Total | 860 | Only `rd_fromDate` and `rd_toDate` changed |

For receipt-backed rentals, complete, unique installment ordinals were paired with unique chronological receipt months. Exact amounts and existing links corroborated the independent pairing; links did not select it. Already regular periods had to agree with this sequence. A disagreement rejects the whole rental. Existing billing-month gaps were preserved, and no receipts or installments were created. For example, rental 250's unpaid tail is October–December 2026; the repair did not incorrectly mark October paid.

Immediately after the calendar phase, the 83-row review queue contained 38 receipts in duplicate billing months, 34 blocked allocations, three receipts with duplicate installment months, seven with no installment month, and one amount/paid-state conflict. Later phases below resolved additional records.

## Rental 83 contract reconstruction, 2026-10-14

The unchanged January 2013–December 2026 contract, 168 complete installment ordinals, and 164 unique billing-month receipts corroborated a narrow reconstruction. Four installment periods became September–December 2013, and five receipt links were reassigned as one cycle. Exact installment amounts and paid coverage were preserved. The rental remains 164 paid / four unpaid, with no duplicate installment months or conflicting receipt allocations. `contract83-package.xml` and `contract83-apply.log` retain the before/after evidence. The post-phase review queue was 77 receipts.

## User-approved rental 232 sequence, 2026-10-14

The user explicitly assigned receipt 15421 to July 2021, 15449 to August, and 15450 to September, then authorized continuing the month sequence. Those three assignments form the ordered head. Remaining rental-232 receipts originally billed July 2021 or later follow actual `rentLicPay_PaymentDate`, old billing date, creation date and receipt ID as deterministic tie breakers. This policy applies only to this reviewed rental; it is not a general inference for other ambiguous receipts.

| Receipt | Correct billing month |
| --- | --- |
| 15421 | July 2021 |
| 15449 | August 2021 |
| 15450 | September 2021 |
| 15423 | October 2021 |
| 15424 | November 2021 |
| 15451 | December 2021 |
| 17025 | January 2022 |
| 26015, final receipt in the sequence | November 2026 |

All 65 receipts and destination installments are 40 each, totaling 2,600. The transaction changed 65 links and 64 billing dates, retaining day/time where the destination month permits. It marked only details 28201, 28202 and 28203 (September–November 2026) paid. December remains unpaid. No actual payment date or amount changed; rental 76's existing paid flags were preserved when three stale cross-rental links were removed.

Every affected receipt and destination was still identical to B4. The contract dates and customer/licence identity were unchanged. Every assigned month lies within the contract, has exactly one positive installment of the exact amount, and has exactly one final receipt. The complete final allocation creates no collision or increased existing receipt-based outstanding balance. An independent calculation matched all 65 planned links, 64 billing dates, three flags, all six before tables and all six expected after tables before apply. See `rental232-independent-package-comparison.log`.

## Application compatibility and pending migration

The current source now accepts both original contract-day schedules and complete, chronologically ordered calendar schedules, retaining genuine historical gaps. Metadata edits preserve existing calendar periods; duration extensions continue from the actual final month. Existing unpaid zero-charge rows are retained, while new payments and extensions still require a positive amount. Paid history remains protected. The detailed statement uses `rd_isPaid` for its paid label, so a zero-charge unpaid row does not become visually paid merely because zero equals zero.

The pending `RestoreArchivedLicencePaymentDates` migration no longer restores a date based on a legacy detail ID alone. It requires unique rental/billing-month/exact-amount evidence, protects later edits and existing metadata, and verifies that no other detail field changed. This revises the pending migration source; it does not rerun a previously applied migration on another database. See [LICENCE-PAYMENT-CONSOLIDATION.md](LICENCE-PAYMENT-CONSOLIDATION.md).

Application and migration changes were built and tested in disposable databases. No application startup, EF migration, schema change, client executable deployment, or Crystal report rendering was performed against After.

## Remaining accounting evidence and header review

The authoritative final exports are in the private evidence directory:

- `postsequence232-reaudit-20261014-ReceiptExceptions.csv`: 71 distinct receipts across 18 rentals.
- `postsequence232-remaining-by-rental.csv`: the same exceptions grouped by rental, with receipt IDs.
- `postsequence232-reaudit-20261014-DetailExceptions.csv`: 28 distinct paid installments with missing receipt evidence by link and/or billing month.
- `final-review-notes-postsequence232-20261014.txt`: interpretation and the two additional related receipts, 18371 and 18372, for rental 75.

The overlapping receipt findings are 12 links to another rental, two missing detail links, 37 same-rental links to another month, 32 receipts in 16 duplicate billing-month groups, eight receipts in four ambiguous installment-month groups, four receipts without a billing-month installment, and four receipts sharing two detail IDs. Do not add these categories or treat duplicate billing months as proof of duplicate cash collections.

Twenty-six paid installments lack a same-rental receipt by link, and 26 lack one by billing month; 24 overlap, giving 28 distinct details. Each 26-row set totals 1,131 in scheduled charges. Missing receipt evidence does not authorize clearing paid flags or charging these clients again. Rental 75 and rental 247 still contain duplicate/out-of-order installment months; the application continues to reject unsafe schedule operations (agreement edits, rate changes, closure, deletion) on those unresolved ledgers. Since 2026-11-26, receipt add/edit/delete requires only valid paid flags and unpaid instalments, not a consistent paid history, so an unrepaired client ledger such as rental 83's can still collect its unpaid months. Moving dates blindly would remove coverage from other documented months.

The header review also found 175 historical cached totals differing from installment sums and nine displayed rate caches differing from the last installment (176 affected headers in total). All 176 cached totals equal B4. Rental 383's rate changed legitimately from 40 to 45 and matches its current installments; it was preserved. Existing payment/report calculations use detail amounts and paid flags; the agreement form recalculates the displayed total from details, and save/rate changes refresh both caches. The nine stale rates affect displayed rate text (only rental 60 is active), not paid balances or extension charges. No bulk header rewrite was made. See `re-audit-header-totals.csv`.

Other preserved historical observations are 31 inactive empty agreements with zero months, 12 blank voucher numbers already blank in B4, and one closed rental's positive unpaid installment (rental 355, June 2023, amount 50) without receipt evidence. These were not converted into payments or deleted.

## Utility and safeguards

`sql/LegacyLicencePaymentReconciliation.cs` and `sql/Invoke-LegacyLicencePaymentReconciliation.ps1` support Preview, Apply, and Rollback against explicitly selected legacy catalogs. They do not load or start the application.

Preview stores a private XML package containing complete original values for the six compared tables, the deterministic correction plans, database identities, amount/month policies, any explicitly confirmed billing-month corrections, and the UTC preview time. Business audit fields stay unchanged; the package and backup record the administrative correction separately. Packages contain sensitive business data and belong outside source control.

Apply takes a checksum-verified SQL Server `COPY_ONLY` backup, acquires the existing licence application lock and table locks in a serializable transaction, verifies all six snapshots, rejects enabled triggers on each table to be updated, and recomputes the plans. It compares the complete expected result before committing. Calendar mode updates only installment dates and executes no receipt UPDATE, including no zero-row UPDATE. Any client change since preview cancels the entire correction. Rollback similarly requires the exact expected post-correction state; it cannot overwrite intervening payments. Older packages without amount/month policies retain their original behavior.

```powershell
sql\Invoke-LegacyLicencePaymentReconciliation.ps1 -Mode Preview `
  -ConfigPath BarakatAlkhreir\App.Config `
  -SourceDatabase BarakeitAlkheirB4 -TargetDatabase BarakeitAlkheirAfter `
  -PackagePath .codex-build\after-reconciliation\new-reviewed-package.xml
```

Use `-UseInstallmentAmount` during preview only when that policy has been explicitly authorized. Add `-CorrectPaymentId <confirmedReceiptId> -CorrectForMonth yyyy-MM` only for a specifically confirmed receipt month. Review the package and its `.links.csv` before using `-Mode Apply`; the package preserves the selected policies.

For the separately authorized calendar phase, use `-UseCalendarMonths -NormalizeUnreceiptedStartMonths` during preview and review `.installment-dates.csv`. Calendar mode keeps receipt corrections separate. Omitting the second switch leaves no-receipt rentals unchanged. Missing month-policy metadata preserves the original day-10 matching behavior for older packages.

Contract reconstruction uses `-RepairContractRentalId <reviewedRentalId>` and requires unchanged contract evidence, complete ordinals, unique exact-amount billing months, and preserved paid coverage. Receipt sequencing is a separate explicit policy: `-SequenceRentalId 232 -SequenceFromMonth 2021-07 -SequenceFirstPaymentIds 15421,15449,15450`. Review both `.links.csv` and `.paid-flags.csv`; only uniquely covered destinations can change from unpaid to paid. Source/destination drift, metadata or plan tampering, enabled triggers, contract overruns, collisions, and increased old-report balances reject the whole package. Apply and guarded rollback update links, billing dates and approved flags atomically.

This run's applied private packages are under `.codex-build/after-reconciliation/`, in application order:

1. `reviewed-package-v2.xml`
2. `installment-amount-package.xml`
3. `august-confirmed-package.xml`
4. `calendar-installment-package-v2.xml`
5. `contract83-package.xml`
6. `rental232-sequence-package.xml`

Preserve all six for guarded rollback in reverse application order. `calendar-installment-package.xml` was an intermediate preview and was not applied. Historical audits remain intact. The respective apply logs contain each verified pre-change backup path. Earlier handoff backups in `corrected-backup.log` and `calendar-corrected-backup.log` predate the final two phases and are historical evidence.

The final six-phase `COPY_ONLY` backup passed `RESTORE VERIFYONLY ... WITH CHECKSUM`. Its location is recorded in `final-six-phase-corrected-backup-20261014.log`; filename `BarakeitAlkheirAfter_CorrectedLicencePayments_20261014_093718_3eb8f3a8.bak` in SQL Server's configured backup directory. No database restore was performed.

## Verification

- The final reconciliation suite passed **5,798 regression assertions**, including all earlier receipt/calendar/contract cases and the new sequence cases. The two disposable SQL Server databases were removed afterward. See `.codex-build/receipt-sequence-tests.log`.
- Coverage includes billing boundaries, explicit month corrections and dependent allocation cycles, date precision, authoritative installment amounts, exact unchanged-row guards, new/edited payments, global collisions, old report balances, package tampering, source/target drift, enabled triggers, SQL constraint failure with atomic rollback, retry, and exact rollback.
- Each applied transaction compared all six tables against its complete expected result before committing. The earlier phases changed only reviewed receipt fields; the calendar phase changed only reviewed installment dates.
- A separate verifier composed all three plans against the original snapshot and used SQL `EXCEPT` in both directions: every one of the six tables matched exactly. It confirmed 92 link changes, three amount changes, one billing-date change, and preservation of the 59 new and two client-edited receipts.
- Independent report checks found all five historical screenshot installments fully covered, zero increased outstanding balances, zero paid flags lost, and zero duplicate destinations introduced by the correction.
- A separate calendar verifier independently derived all 860 dates and checked all six live tables using SQL `EXCEPT` in both directions. All 12 difference counts were zero. Exactly 419 changed rows remained paid and 441 remained unpaid; every other detail field and all 25,378 receipt rows were unchanged. The 59 client-added receipts were also explicitly checked. No duplicate months were introduced. See `calendar-independent-plan-comparison.log` and `calendar-independent-verify.log`.
- Calendar tests include leap years, time precision, zero-charge no-receipt periods, whole-rental rejection, package drift/tampering, transactional failure, exact rollback, and a receipt trigger rejecting every UPDATE. Calendar Apply and Rollback pass with that trigger enabled.
- The final calendar preview found zero remaining date corrections. Later reconstruction corrected four already-calendar-shaped but misplaced rental-83 periods. All 26,910 periods remain normalized, rentals 39 and 52 fully paid, and no migration history was created.
- Sequence regressions cover explicit anchor order, payment-date ties, date precision, contract bounds, unchanged B4 contracts, a foreign stale link whose original installment stays paid, three approved false-to-true flags, exact six-table comparison, package tampering, source/target drift, triggers, constraint failure after receipt writes, retry, and exact guarded rollback.
- An independent live verifier confirmed the sequence's full six-table expected state after apply, including all protected client receipts and B4-paid flags. See `rental232-independent-verify.log`.
- A second independent verifier reconstructed all six packages from the original After snapshot. All 12 SQL `EXCEPT` comparisons (both directions for each table) returned zero differences. It confirmed the net counts above, all 25,326 B4-paid installments still paid, all protected client receipts exact, all five historical screenshot periods covered, and no increased existing report balance. See `independent-composed-postsequence232-final-20261014.log`.
- The fresh final audit records 383 rental headers, 26,910 installments (25,388 paid / 1,522 unpaid), and 25,378 receipts. It found zero unpaid installments with same-rental receipt evidence by link or billing month. Remaining historical exceptions are listed above; see `independent-state-postsequence232-reaudit-20261014.log`.
- Fresh isolated application builds passed. The lifecycle suite passed **333 assertions**; pending migration/startup tests passed **471 assertions**; recovery/report tests passed **285 assertions**. These used disposable databases, not After. Relevant logs are `application-calendar-verification.log` in the private evidence directory and `.codex-build/pending-date-recovery/{payment-merge-tests,receipt-recovery-tests}.log`.
- All 383 current rental headers have existing customer/licence references, matching installment counts and complete unique ordinal sequences. See `final-header-relations.log`.
- No EF migration history or integrated receipt columns were created in After. The existing user configuration edits were preserved. Source changes are not evidence of a client deployment or rendered Crystal report.

Run the isolated regression harness with:

```powershell
tests\Run-LegacyLicencePaymentReconciliationTests.ps1
```
