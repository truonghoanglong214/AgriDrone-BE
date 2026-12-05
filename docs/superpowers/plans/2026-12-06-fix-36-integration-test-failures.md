# Fix 36 AgriDrone.IntegrationTests Failures Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Eliminate all 36 failures in `AgriDrone.IntegrationTests` (currently 52/88 passing, 36/88 failing) so all 88 integration tests accurately validate the current V3 production invariants without weakening any production constraint.

**Architecture:** Root-cause analysis of `/home/hoanglong/Downloads/Windows PowerShell 5.1.txt` shows all 36 failures stem from 8 concrete test-fixture / test-assertion drifts behind V3-04, V3-05E, V3-06, and commit `5d80b8da` (plus Docker-vs-host clock skew on PostgreSQL `NOW()`), with one defensive 1-line case-insensitivity alignment in `SurveyPaymentProcessingRepository.ReadDepositReversalSourceAsync`. Fixing `V303H2IntegrationTestBase` first unblocks 23/36 tests at once, followed by focused updates in the 5 affected test classes.

**Tech Stack:** .NET 10, C# 14, xUnit, EF Core, Npgsql / PostgreSQL 17 + PostGIS 3.5.

**Spec:** Failure log `/home/hoanglong/Downloads/Windows PowerShell 5.1.txt` (run command: `dotnet test backend/tests/AgriDrone.IntegrationTests/AgriDrone.IntegrationTests.csproj -c Release`), `docs/contracts/survey-business-v3.md`, and commit `5d80b8da` ("fix refund", Dec 3, 2026).

## Global Constraints

- **Build check only during code edits (`AGENTS.md`):** Run `dotnet build backend/AgriDrone.sln --no-restore --nologo` (must achieve 0 Warning, 0 Error). Do **not** run `dotnet test` automatically unless explicitly requested by the user.
- **Zero weakening of production invariants:** Keep all PostgreSQL check constraints (`ck_farm_base_map_versions_baseline_lineage`, `ck_survey_refund_obligations_status_time`), `SurveyInvoiceFunding` currency integrity checks, `ProviderTransactionId` fail-closed guards, `DefaultSpatialPolicySeeder` fail-closed config, and `SurveyTransitionGuard.EnsureTimestamp` intact.
- **Authoritative cancellation business rule (commit `5d80b8da`):** Cancellation retains the collected deposit (`RetainedAmount = Math.Min(deposit, available)`, `RefundAmount = 0m`, persisted in `CancellationRetention`), creates no `SurveyRefundObligation`, and late payment after cancellation persists an immutable `SurveyFundingReceipt` (`LATE_RECEIPT_AFTER_CANCELLATION`) without creating a `SurveyRefundObligation`. Refunds apply only to final-result quality complaints (`QualityRefundCase`).
- **Fail-closed safety flags (`AGENTS.md`):** Do not modify `PublicIntakeEnabled` or `SurveyPayments:Enabled`.

## Root-Cause-to-Failure Coverage Matrix (36 / 36)

| Root Cause | Failed Count | Affected Tests | Owning Task |
|---|---:|---|---|
| **RC-1:** `V3SurveyReleaseStore` is now wired into DI (V3-06); DB-free test hits `127.0.0.1:1` | 1 | `V3BaselineDeliveryProofTests.ProductionIntakeFailsClosedWhenReleaseStoreIsNotImplemented` | Task 5 |
| **RC-2:** `SeedV3OrderGraphAsync(isFollowUp: true)` violates `ck_farm_base_map_versions_baseline_lineage` & omits `baseline_map_version_id` / `farm_boundaries` | 6 | `V303H2FundingAcceptanceTests.Scenario03T01MatrixFundingEnforcesDepositGateForCapture` (`isFollowUp: true`, MAP & COMBO); `V3OwnerCancellationCutoffIntegrationTests.OwnerListAndDetailReturnTheSameCancellationState` (3 cases); `V3QualityRefundAndSettlementIntegrationTests.LegacyClaimWindowStillUsesSevenCalendarDays` | Task 1 |
| **RC-3:** `SeedReleaseArtifactsAsync` queries `SpatialPolicy.DefaultPolicyId` which is not seeded when `CreateContext` omits `IConfiguration` | 7 | `V3QualityRefundAndSettlementIntegrationTests.ClaimWorkflowUsesTheStoredReleaseDeadlineForReadsAndSubmissions` (6 cases); `ReleaseTransactionKeepsThePinnedClaimWindowWhenTheActiveBundleChanges` | Task 4 |
| **RC-4:** `SeedV3OrderGraphAsync` omits `currency = 'VND'` on `survey.survey_orders`, tripping `SurveyInvoiceFunding` currency integrity (`REFUND_RECONCILIATION_HOLD`) | 10 | `V303H2AppointmentRaceTests` (2 tests); `V303H2CancellationAcceptanceTests` (7 tests, including 3 cutoff/no-start cases where `allowed: true`); `V303H2CaptureTransactionRaceTests.Scenario03T04StartCaptureVsCancellationDeterministicBarrierRace(False)` | Task 1 (+ Task 3 for `5d80b8da` assertions) |
| **RC-5:** `Scenario03T11RefundCap` uses obsolete columns (`provider_event_id`, `provider_reference`), wrong enum literals, `NULL` `origin_decision_id`, missing status timestamps, and duplicates the 100k deposit receipt | 1 | `V303H2CancellationAcceptanceTests.Scenario03T11RefundCapEnforcesActiveReservationsAndCompletedRefunds` | Task 3 |
| **RC-6:** `ProcessSurveyPaymentEventCommand` omits `ProviderTransactionId`, triggering `MISSING_PROVIDER_TRANSACTION_ID_REQUIRES_RECONCILIATION` | 3 | `V303H2FundingAcceptanceTests.Scenario03T01MatrixFundingEnforcesDepositGateForCapture` (`isFollowUp: false`, MAP & COMBO); `Scenario03T01PaymentEventNegativeValidationAndIdempotencyMatrix` (plus unblocks `isFollowUp: true` & `Scenario03T02`) | Task 2 |
| **RC-7:** `Scenario03T04` reversal test inserts `survey_payments` with mismatched `provider` casing (`'sepay'` vs `'SEPAY'`) and unrelated `provider_reference`, so `ReadDepositReversalSourceAsync` returns `null` | 1 | `V303H2FundingAcceptanceTests.Scenario03T04FundingReversalClosesCaptureGateAndPersistsImmutableFact` (+ deterministic fix for `Scenario03T04StartCaptureVsFundingReversalDeterministicBarrierRace`) | Task 1 + Task 2 |
| **RC-8:** Docker PostgreSQL `NOW()` drifts ahead of host `DateTimeOffset.UtcNow` on seeded `survey_appointments` (and `survey_payments`), tripping `SurveyTransitionGuard.EnsureTimestamp` (`occurredAt < updatedAt`) | 7 | `V303H2AppointmentRaceTests.Scenario03T03ConcurrentAppointmentConfirmAndRescheduleSerializesWithOptimisticLock`; `FailedPreflightCanBePostponedAndPreparedAgainWithTheSameChecklistDefinition`; `V303H2FundingAcceptanceTests.Scenario03T02IdempotentDuplicateCallbackAndLatePaymentAfterCancellation`; `V303H2CancellationAcceptanceTests.OwnerCancellationAfterHistoricFlightRequiresReview(MAP)`; `Scenario03T10NoShowUsesPinnedFreeAllowance` (2 cases); `V303H2CaptureTransactionRaceTests.Scenario03T06QualityReflightEnforcesSingleActiveSuccessorAndReusesDeposit` | Task 1 + Task 2 |

**Total:** 1 + 6 + 7 + 10 + 1 + 3 + 1 + 7 = **36 / 36 failures accounted for.**

## Review Focus

1. **Follow-up order secondary gates after `ck_farm_base_map_versions_baseline_lineage` passes:** `PrepareAttemptAsync` also requires `survey_orders.baseline_map_version_id IS NOT NULL` and an `APPROVED` `farm.farm_boundaries` row (`ResolveAndPinFollowUpBoundaryAsync`); both must be seeded in Task 1.
2. **Out-of-order payment timestamp boundary in `Scenario03T01PaymentEventNegativeValidationAndIdempotencyMatrix`:** `staleTime` is `UtcNow.AddMinutes(-5)` and `eventTime` is `UtcNow.AddSeconds(-15)`; seeding `survey_payments` with host UTC `UtcNow.AddMinutes(-1)` (not `-5`) keeps `staleTime < updated_at < eventTime` deterministic across any Docker clock skew (Task 2).
3. **Secondary `5d80b8da` assertions hidden behind RC-4 and RC-8:** Every cancellation test that previously failed with `REFUND_RECONCILIATION_HOLD` or `EnsureTimestamp` will proceed to assert `RefundAmount` / `RetainedAmount` / `SurveyRefundObligation` / `CancellationRetention`; all 8 affected assertions across `V303H2CancellationAcceptanceTests`, `V303H2AppointmentRaceTests`, and `V303H2FundingAcceptanceTests` must be aligned in Tasks 2–3.
4. **FK & check-constraint integrity on `survey_refund_obligations` in `Scenario03T11RefundCap`:** `origin_decision_id` is NOT NULL with composite FK `fk_survey_refund_obligations_decision_order` to `survey_cancellation_decisions(id, survey_order_id)`, enum values are `UPPER_SNAKE_CASE`, and `status = 'COMPLETED'` requires non-null `reserved_at`, `executing_at`, `completed_at` (Task 3).
5. **Multi-order `SpatialPolicy` reuse in `ReleaseTransactionKeepsThePinnedClaimWindowWhenTheActiveBundleChanges`:** `SeedReleaseArtifactsAsync` runs twice on the same database (`oldOrder` and `newOrder`); seeding `SpatialPolicy.DefaultPolicyId` must be idempotent (`SingleOrDefaultAsync` then insert only if null) so the second call does not trigger a duplicate-PK error (Task 4).

---

### Task 1: Fix Shared Test Fixture in `V303H2IntegrationTestBase`

**Files:**
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs:145-156`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs:212-540`

**Interfaces:**
- Consumes: PostgreSQL schema constraints in `FarmBaseMapVersionConfiguration`, `FarmBoundaryConfiguration`, `SurveyOrderConfiguration`, `SurveyFundingReceiptConfiguration`.
- Produces: Updated `V3OrderTestGraph` (backward-compatible optional trailing fields `Guid? DepositReceiptId = null, string? DepositPaymentReference = null`) and `SeedV3OrderGraphAsync(...)` seeding valid `currency`, follow-up baseline lineage + approved boundary, `'sepay'` provider casing, and host-clock UTC timestamps (`seededAt = now.AddMinutes(-5)`).

- [ ] **Step 1: Extend `V3OrderTestGraph` with optional trailing deposit receipt fields**

In `backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs:145-155`, append two optional trailing parameters with `= null` defaults so no existing caller breaks:

```csharp
public sealed record V3OrderTestGraph(
    Guid TenantId,
    Guid FarmId,
    Guid DroneId,
    Guid OrderId,
    Guid RequestId,
    Guid ManagerUserId,
    Guid OwnerUserId,
    Guid AdminUserId,
    Guid ObligationId,
    Guid PolicyVersionId,
    Guid? DepositReceiptId = null,
    string? DepositPaymentReference = null);
```

- [ ] **Step 2: Replace PostgreSQL `NOW()` with host UTC timestamps in `SeedV3OrderGraphAsync`**

Compute deterministic host UTC timestamps once at `V303H2IntegrationTestBase.cs:291`:
- `var now = DateTimeOffset.UtcNow;`
- `var seededAt = now.AddMinutes(-5);`
- `var previousCreatedAt = now.AddDays(-30);`
- `var previousUpdatedAt = now.AddDays(-20);`

Use `'{seededAt:O}'` in place of `NOW()` / `NOW() - INTERVAL '1 minute'` for all seeded `created_at`, `updated_at`, `assigned_at`, `effective_from`, `evaluated_at`, `confirmed_at`, `satisfied_at`, `received_at`, `allocated_at`, and `ended_at` (when `!isAssignedManager`) columns, and `'{previousCreatedAt:O}'` / `'{previousUpdatedAt:O}'` in place of `NOW() - INTERVAL '30 days'` / `NOW() - INTERVAL '20 days'`.

- [ ] **Step 3: Add `currency = 'VND'` to both `survey.survey_orders` inserts**

In `V303H2IntegrationTestBase.cs:403-412` (`previousOrderId`) and `448-458` (`orderId`), include column `currency` with value `'VND'`.

- [ ] **Step 4: Fix follow-up baseline lineage, `baseline_map_version_id`, and approved `farm.farm_boundaries`**

In `V303H2IntegrationTestBase.cs:387-432` (when `isFollowUp` is `true`):
1. Generate `var farmBoundaryId = Guid.NewGuid();`.
2. Before inserting `farm.farm_base_map_versions`, insert an `APPROVED` `farm.farm_boundaries` row with `id = farmBoundaryId`, `version_number = 1`, `geometry = ST_GeomFromText('POLYGON((106.49 10.49, 106.51 10.49, 106.51 10.51, 106.49 10.51, 106.49 10.49))', 4326)`, `source = 'SYSTEM_MANAGER'::system.farm_boundary_source`, `source_survey_request_id = previousRequestId`, `submitted_by = managerUserId`, `status = 'APPROVED'::system.farm_boundary_status`, `reviewed_by = ownerUserId`, `reviewed_at = previousUpdatedAt`, `review_reason = 'Approved fixture boundary'`, `created_at = previousCreatedAt`, `updated_at = previousUpdatedAt`.
3. Update the `INSERT INTO farm.farm_base_map_versions` to set `is_baseline = TRUE`, `baseline_map_version_id = '{{farmBaseMapVersionId}}'`, `farm_boundary_version_id = '{{farmBoundaryId}}'`, `status = 'PUBLISHED'::system.farm_base_map_status`, `created_at = '{{previousUpdatedAt:O}}'`, `updated_at = '{{previousUpdatedAt:O}}'`.
4. Add `baseline_map_version_id` column (value `{{farmBaseMapVersionSql}}`) to the main `INSERT INTO survey.survey_orders` at lines 448-458.

- [ ] **Step 5: Normalize seeded deposit receipt provider to `'sepay'` and return receipt metadata**

In `V303H2IntegrationTestBase.cs:506-540`:
- Compute `var depositPaymentReference = $"REF-{receiptId:N}";`.
- Change `'SEPAY'` to `'sepay'` on line 516 and use `'{{depositPaymentReference}}'`.
- Return `DepositReceiptId: isSatisfiedDeposit ? receiptId : null` and `DepositPaymentReference: isSatisfiedDeposit ? depositPaymentReference : null` in `V3OrderTestGraph`.

- [ ] **Step 6: Build check and commit**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

```bash
git add backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs
git commit -m "test(integration): fix V3 order fixture currency, baseline lineage, and clock skew"
```

---

### Task 2: Fix `V303H2FundingAcceptanceTests` and Case-Insensitive Provider Lookup in Reversal Reader

**Files:**
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyPaymentProcessingRepository.cs:383-396`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:61-145`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:164-260`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:263-335`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:338-460`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:463-505`

**Interfaces:**
- Consumes: `V3OrderTestGraph.DepositReceiptId` and `V3OrderTestGraph.DepositPaymentReference` from Task 1; `ProcessSurveyPaymentEventCommand(..., string? ProviderTransactionId = null)`.
- Produces: Consistent case-insensitive provider match in `SurveyPaymentProcessingRepository.ReadDepositReversalSourceAsync` and green funding/reversal integration tests.

- [ ] **Step 1: Align `ReadDepositReversalSourceAsync` provider comparison with case-insensitive matching**

In `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyPaymentProcessingRepository.cs:390`, change:
`AND receipt.provider = {{payment.Provider}}`
to:
`AND LOWER(receipt.provider) = LOWER({{payment.Provider}})`
matching line 238 of the same file and `SurveyInvoiceFunding.cs:401`.

- [ ] **Step 2: Supply `ProviderTransactionId` and host UTC timestamps in `Scenario03T01MatrixFundingEnforcesDepositGateForCapture` and `Scenario03T01PaymentEventNegativeValidationAndIdempotencyMatrix`**

In `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs`:
1. In `Scenario03T01MatrixFundingEnforcesDepositGateForCapture` (lines 66-73, 100-109, 131-140):
   - Seed `survey.survey_payments` with host UTC `var paymentSeededAt = DateTimeOffset.UtcNow.AddMinutes(-1);` (`'{paymentSeededAt:O}'`) instead of `NOW()`.
   - Pass unique non-empty `ProviderTransactionId` (`$"tx-partial-{Guid.NewGuid():N}"` and `$"tx-final-{Guid.NewGuid():N}"`) on both `ProcessSurveyPaymentEventCommand` calls.
2. In `Scenario03T01PaymentEventNegativeValidationAndIdempotencyMatrix` (lines 352-358, 387-456):
   - Seed `survey.survey_payments` with host UTC `var paymentSeededAt = DateTimeOffset.UtcNow.AddMinutes(-1);` (`'{paymentSeededAt:O}'`) so `staleTime = UtcNow.AddMinutes(-5)` is strictly `< updated_at` and `eventTime = UtcNow.AddSeconds(-15)` is `> updated_at`.
   - Pass `ProviderTransactionId` on `firstResult` (`var successTxId = $"tx-idemp-{Guid.NewGuid():N}";`) and the same `successTxId` on `dupResult` (and distinct tx IDs on wrong-currency / wrong-ref commands).

- [ ] **Step 3: Fix `Scenario03T02IdempotentDuplicateCallbackAndLatePaymentAfterCancellation` for host clock, `ProviderTransactionId`, and commit `5d80b8da`**

In `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs:164-260`:
1. Seed `survey.survey_payments` with host UTC `DateTimeOffset.UtcNow.AddMinutes(-1)` instead of `NOW()`.
2. Pass a non-empty `ProviderTransactionId: $"tx-late-{Guid.NewGuid():N}"` on `paymentCmd` (line 226).
3. Assert `result.IsSuccess` and `Assert.Equal("LATE_RECEIPT_AFTER_CANCELLATION", result.Value.Disposition);`.
4. Update lines 245-259 to match commit `5d80b8da`:
   - Verify immutable `SurveyFundingReceipt` was persisted for the late receipt (`Assert.Equal(1, receipts.Count)` and `receipt.Amount == 100000m`).
   - Verify no `SurveyRefundObligation` was auto-created (`Assert.Empty(refundObligations)`).
   - After duplicate callback (`dupResult.Value.Duplicate == true`), verify `SurveyFundingReceipt` count remains `1` and `SurveyRefundObligation` count remains `0`.

- [ ] **Step 4: Link `survey_payments` to the seeded deposit receipt in both `Scenario03T04` reversal tests**

In `backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs`:
1. In `Scenario03T04FundingReversalClosesCaptureGateAndPersistsImmutableFact` (lines 265-280) and `Scenario03T04StartCaptureVsFundingReversalDeterministicBarrierRace` (lines 465-480):
   - Use `var providerReference = seeded.DepositPaymentReference!;` instead of generating an unrelated `REF-...`.
   - Seed `survey.survey_payments` with host UTC `DateTimeOffset.UtcNow.AddMinutes(-1)` instead of `NOW() - INTERVAL '1 minute'`.
   - Update `survey.survey_funding_receipts SET survey_payment_id = '{paymentId}' WHERE id = '{seeded.DepositReceiptId!.Value}';` in the same setup SQL so the receipt and payment are explicitly linked.

- [ ] **Step 5: Build check and commit**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

```bash
git add backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyPaymentProcessingRepository.cs backend/tests/AgriDrone.IntegrationTests/V303H2FundingAcceptanceTests.cs
git commit -m "test(integration): pass ProviderTransactionId, link reversal receipts, and align late-payment assertions"
```

---

### Task 3: Align `V303H2CancellationAcceptanceTests` and `V303H2AppointmentRaceTests` with `5d80b8da` & Fix `Scenario03T11RefundCap` SQL

**Files:**
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:48-74`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:141-156`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:283-350`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:563-658`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:703-711`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2AppointmentRaceTests.cs:245-255`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2AppointmentRaceTests.cs:314-317`

**Interfaces:**
- Consumes: Task 1's `SeedV3OrderGraphAsync` (`currency = 'VND'`, host UTC timestamps) and `CancellationRetention` (`SurveyOrderId`, `Amount`, `CancellationDecisionId`).
- Produces: Green cancellation and appointment-race integration suites aligned with commit `5d80b8da` and real schema constraints.

- [ ] **Step 1: Update `V303H2CancellationAcceptanceTests` assertions to the Dec-3 no-cancellation-refund rule (`5d80b8da`)**

Update the following assertions in `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs`:
1. `OwnerCancellationUsesPinnedDeadlineAndAllowsReplayAfterIt` (line 54): assert `Assert.Equal(0m, result.RefundAmount);` and `Assert.Equal(100_000m, result.RetainedAmount);`.
2. `AssertCancellationFactsAsync` (lines 703-711): assert `SurveyCancellationDecision` count == `count`, `CancellationRetention` count == `count`, and `SurveyRefundObligation` count == `0`.
3. `Scenario03T10CustomerBeforeCaptureAndOperationalPostponementRefundFullDeposit` (lines 145-155): assert `decision.RefundAmount == 0m`, `decision.RetainedAmount == 100000m`, `CancellationRetention` exists with `Amount == 100000m`, and `SurveyRefundObligation` count == `0`.
4. `Scenario03T10OperationalPostponementHasZeroRetention` (lines 308-312): assert `decision.RefundAmount == 0m`, `decision.RetainedAmount == 100000m`, and `CancellationRetention` exists with `Amount == 100000m`.
5. `Scenario03T10ServiceFailureReturnsFullDeposit` (lines 340-349): assert `result.RefundAmount == 0m`, `result.RetainedAmount == 100000m`, `CancellationRetention` exists with `Amount == 100000m`, and `SurveyRefundObligation` count == `0`.

- [ ] **Step 2: Rewrite `Scenario03T11RefundCapEnforcesActiveReservationsAndCompletedRefunds` fixture SQL and assertions**

In `backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs:564-658`, replace the fragile raw SQL inserts with EF Core domain factories (`SurveyCancellationDecision.Create`, `SurveyRefundObligation.Create`, `SurveyFundingReceipt.Create`) via `CreateContext(DatabaseName)`:
1. **Part 1 (`seeded`, `isSatisfiedDeposit: true` — already has one 100,000 VND receipt + allocation):**
   - Do **not** insert a duplicate 100,000 VND receipt.
   - Read the order's `SurveyOrderCommercialSnapshot` to obtain `CancellationPolicyId` / `CancellationPolicyVersionNumber`, construct a prior `SurveyCancellationDecision.Create(...)` (distinct `operationId`, `confirmedReceiptsAmount: 100_000m`, `retainedAmount: 100_000m`, `refundAmount: 0m`, `createdAt: seededTime`) and a pending `SurveyRefundObligation.Create(..., SurveyRefundOriginKind.CancellationReturn, priorDecision.Id, 40_000m, "VND", seededTime)`, persist both via `SaveChangesAsync()`.
   - Call `CancelOrderAsync` and assert `cancelRes.Success`, `Assert.Equal(0m, cancelRes.RefundAmount);`, and `Assert.Equal(60_000m, cancelRes.RetainedAmount);` (available cap = 100,000 - 40,000 = 60,000).
2. **Part 2 (`overSeeded`, `isSatisfiedDeposit: false` — no duplicate receipt):**
   - Pass `isSatisfiedDeposit: false` to `SeedV3OrderGraphAsync`.
   - Persist one 50,000 VND `SurveyFundingReceipt.Create(..., provider: "sepay", providerTransactionId: $"tx-over-{Guid.NewGuid():N}", amount: 50_000m, currency: "VND", paymentReference: $"REF-{Guid.NewGuid():N}", ...)` plus a prior `SurveyCancellationDecision.Create(...)` and a completed `SurveyRefundObligation.Create(..., 80_000m, "VND", seededTime)` transitioned via `MarkReserved(seededTime)`, `MarkExecuting(seededTime)`, `MarkCompleted(seededTime)` (satisfying `ck_survey_refund_obligations_status_time`).
   - Call `CancelOrderAsync` and assert `overCancelRes.Success == false` and `Assert.Equal("REFUND_RECONCILIATION_HOLD", overCancelRes.ErrorCode);`.

- [ ] **Step 3: Update `V303H2AppointmentRaceTests` cancellation assertions to match `5d80b8da`**

In `backend/tests/AgriDrone.IntegrationTests/V303H2AppointmentRaceTests.cs`:
1. `OwnerConfirmedCaptureStartChangesOnlyWhenOwnerConfirmsReplacement` (lines 246-254): assert `Assert.Equal(0m, cancelled.RefundAmount);`, `Assert.Equal(100_000m, cancelled.RetainedAmount);`, `Assert.Equal(1, await context.Set<CancellationRetention>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));`, and `Assert.Equal(0, await context.Set<SurveyRefundObligation>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));`.
2. `OwnerConfirmationAndCancellationCommitOnlyOneOutcomeForTheSameOrderVersion` (lines 314-316): assert `Assert.Equal(expectedFacts, await verify.Set<CancellationRetention>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));` and `Assert.Equal(0, await verify.Set<SurveyRefundObligation>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));`.

- [ ] **Step 4: Build check and commit**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

```bash
git add backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs backend/tests/AgriDrone.IntegrationTests/V303H2AppointmentRaceTests.cs
git commit -m "test(integration): fix refund-cap SQL fixture and align cancellation retention assertions"
```

---

### Task 4: Ensure Default `SpatialPolicy` Is Seeded in `V3QualityRefundAndSettlementIntegrationTests`

**Files:**
- Modify: `backend/tests/AgriDrone.IntegrationTests/V3QualityRefundAndSettlementIntegrationTests.cs:339-348`

**Interfaces:**
- Consumes: `SpatialPolicy.DefaultPolicyId` and `SpatialPolicy.CreateDefault(DateTimeOffset effectiveFrom, Guid createdBy, string evidenceReference)` from `AgriDrone.Modules.Surveys.Domain`.
- Produces: Idempotent spatial policy availability in `SeedReleaseArtifactsAsync` for all 7 affected tests.

- [ ] **Step 1: Seed `SpatialPolicy.DefaultPolicyId` on demand in `SeedReleaseArtifactsAsync`**

In `backend/tests/AgriDrone.IntegrationTests/V3QualityRefundAndSettlementIntegrationTests.cs:340-341`, replace:

```csharp
var spatial = await db.Set<SpatialPolicy>().AsNoTracking()
    .SingleAsync(row => row.Id == SpatialPolicy.DefaultPolicyId);
```

with an idempotent lookup-or-create:

```csharp
var spatial = await db.Set<SpatialPolicy>().AsNoTracking()
    .SingleOrDefaultAsync(row => row.Id == SpatialPolicy.DefaultPolicyId);
if (spatial is null)
{
    spatial = SpatialPolicy.CreateDefault(
        recordedAt.AddDays(-1),
        seeded.AdminUserId,
        "INTEGRATION-TEST-DEFAULT-SPATIAL-POLICY");
    db.Set<SpatialPolicy>().Add(spatial);
    await db.SaveChangesAsync();
}
```

- [ ] **Step 2: Build check and commit**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

```bash
git add backend/tests/AgriDrone.IntegrationTests/V3QualityRefundAndSettlementIntegrationTests.cs
git commit -m "test(integration): seed default SpatialPolicy in V3QualityRefundAndSettlementIntegrationTests"
```

---

### Task 5: Update `V3BaselineDeliveryProofTests` for V3-06 `V3SurveyReleaseStore`

**Files:**
- Modify: `backend/tests/AgriDrone.IntegrationTests/V3BaselineDeliveryProofTests.cs:11-33`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V3BaselineDeliveryProofTests.cs:121-137`

**Interfaces:**
- Consumes: `DependencyInjection.AddAgriDroneDatabase`, `V3SurveyReleaseStore`, `UnavailableV3BaselineDeliveryProofReader`, `V3FollowUpBaselineEligibilityReader`.
- Produces: DB-free component test verifying both DI wiring of `V3SurveyReleaseStore` and fail-closed behavior of `UnavailableV3BaselineDeliveryProofReader` without attempting a TCP connection to `127.0.0.1:1`.

- [ ] **Step 1: Update `ProductionIntakeFailsClosedWhenReleaseStoreIsNotImplemented`**

In `backend/tests/AgriDrone.IntegrationTests/V3BaselineDeliveryProofTests.cs:18-31` (adding `using AgriDrone.IntegrationContracts.Surveys;`):
1. Verify DI wiring without opening a network socket:
   - Resolve `IV3BaselineDeliveryProofReader` and `IV3ResultReleaseProofReader` from `CreateServices()` and assert both resolve to `V3SurveyReleaseStore`.
2. Verify fail-closed intake when release store is unavailable (explicit `UnavailableV3BaselineDeliveryProofReader` registered in `V3FollowUpBaselineEligibilityReader` with an unconfigured `DbContext` — never touches PostgreSQL):
   - `var reader = new V3FollowUpBaselineEligibilityReader(new UnavailableV3BaselineDeliveryProofReader());`
   - `using var context = new DbContext(new DbContextOptions<DbContext>());`
   - `var result = await reader.GetEligibleAsync(context, TenantId, FarmId);`
   - Assert `IsEligible == false`, `BaseMapVersionId == null`, `SourceOrderId == null`, and `Assert.Contains("release evidence is not available", result.RejectionReason);`.

- [ ] **Step 2: Build check and commit**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

```bash
git add backend/tests/AgriDrone.IntegrationTests/V3BaselineDeliveryProofTests.cs
git commit -m "test(integration): update V3BaselineDeliveryProofTests for V3-06 release store wiring"
```

---

### Task 6: Final Solution Build Check & Verification Handoff

**Files:**
- Verify only (no code edits expected).

- [ ] **Step 1: Run full solution build check**

Run: `dotnet build backend/AgriDrone.sln --no-restore --nologo`
Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

- [ ] **Step 2: Verify clean diff and hand off exact test command to user**

Run: `git status` and `git diff --stat HEAD~5` (or against starting commit `d3e91e8a`).
Confirm only the 7 planned files were modified (`V303H2IntegrationTestBase.cs`, `SurveyPaymentProcessingRepository.cs`, `V303H2FundingAcceptanceTests.cs`, `V303H2CancellationAcceptanceTests.cs`, `V303H2AppointmentRaceTests.cs`, `V3QualityRefundAndSettlementIntegrationTests.cs`, `V3BaselineDeliveryProofTests.cs`).

Provide the user with the exact verification command to run on their Windows/Docker environment (respecting `AGENTS.md` rule not to run `dotnet test` automatically):

```powershell
dotnet test backend/tests/AgriDrone.IntegrationTests/AgriDrone.IntegrationTests.csproj -c Release --logger "trx;LogFileName=RUN04_Integration.trx" --results-directory C:\Users\MSIMR\Downloads\test_results
```
