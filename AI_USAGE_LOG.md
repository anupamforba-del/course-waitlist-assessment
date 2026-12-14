# AI Prompt & Engineering Use Record

**Candidate:** Anupam Verma  
**Date:** December 13, 2026  

This log records how I used an AI coding assistant during this assessment—what I asked, what it proposed, what I accepted, edited, or rejected, and how I independently verified the final code on my local machine. No credentials, secrets, or sensitive data were included in any prompt.

**Scope of AI Assistance:** AI was used as a design sounding board, code reviewer, and test/documentation drafting partner across `Models.cs`, `CourseWaitlistService.cs`, `Tests.cs`, `CourseWaitlist.csproj`, `DESIGN_SPEC.md`, and `README.md`. All architectural decisions, invariant definitions, final edits, and local build/test verifications were reviewed and owned by me.

---

## Interaction 1: Service Boundary & Data Structure Selection

* **My Prompt:**
  > "I'm building a minimal, zero-dependency C# (.NET 8+) in-memory service for a single course offering with Enroll, Drop, and FIFO waitlist promotion. No frontend, no DB, no extra packages. Draft the core models and service interface using typed result records instead of throwing exceptions for expected business outcomes."
* **AI Suggestion Summary:**
  Proposed `HashSet<string>` for enrolled learners, `Queue<string>` for the waitlist, and `async Task<EnrollmentResult>` method signatures with `bool` helpers.
* **My Decision:** **Edited**
* **What I Changed & Why:**
  * **Replaced `Queue<string>` with `LinkedList<string>` + `Dictionary<string, LinkedListNode<string>>`:** A waitlisted learner should be able to drop from the waitlist cleanly. `Queue<string>` cannot remove an arbitrary middle element without rebuilding the queue; the linked-list + index pair gives `O(1)` FIFO enqueue/dequeue, `O(1)` duplicate lookup, and `O(1)` mid-queue removal.
  * **Removed `async Task<...>` wrappers:** All operations are synchronous in-memory transitions; fake async adds noise without benefit.
  * **Kept** the typed result records (`EnrollmentResult`, `DropResult`) and explicit status enums.
* **Files Informed:** `Models.cs`, `CourseWaitlistService.cs`, `DESIGN_SPEC.md` (Section 2).
* **Verification:** Confirmed `O(1)` removal and preserved FIFO ordering with `Drop_WaitlistedLearner_RemovesFromQueueWithoutPromotion`.

---

## Interaction 2: Eligibility Drift at Promotion Time

* **My Prompt:**
  > "What happens if a learner passes prerequisites when joining the waitlist, but loses eligibility before a seat opens? Walk through 'skip-and-remove' vs 'skip-and-retain' and how each impacts the queue invariants."
* **AI Suggestion Summary:**
  Suggested a "skip-and-retain" strategy where ineligible learners stay in the queue while scanning forward for the next eligible learner, plus a `WaitlistPolicyMode` enum and strategy interface so the caller could configure the policy at runtime.
* **My Decision:** **Rejected**
* **Why I Rejected It:**
  * **Scope boundary:** The assessment explicitly forbids building a configurable policy engine. I rejected the strategy pattern and policy toggle.
  * **Invariant violation:** Retaining ineligible learners in the queue breaks the work-conserving invariant (`waitlist.Count > 0 ==> enrolled.Count == capacity`) when only ineligible learners remain, and causes repeated `O(N)` scanning on every subsequent drop.
  * I implemented **Skip-and-Remove** consistently and exposed `SkippedIneligibleLearners` on `DropResult` so callers have full visibility into who was skipped.
* **Files Informed:** `CourseWaitlistService.cs` (`Drop` promotion loop), `DESIGN_SPEC.md` (Section 4).
* **Verification:** Verified with `Drop_EligibilityDrift_SkipsAndRemovesIneligibleWaitlistedLearner` and `Drop_AllWaitlistedIneligible_LeavesSeatOpenAndClearsQueue`.

---

## Interaction 3: Concurrency Review & Non-Flaky Parallel Test

* **My Prompt:**
  > "Review my Enroll and Drop methods for race conditions under concurrent requests. Help me write a focused concurrency test that checks capacity and invariants without relying on Thread.Sleep."
* **AI Suggestion Excerpt (Rejected Pattern):**
  ```csharp
  // AI initially proposed independent lock-free collections:
  private readonly ConcurrentDictionary<string, byte> _enrolled = new();
  private readonly ConcurrentQueue<string> _waitlist = new();
  if (_enrolled.Count < _capacity) _enrolled.TryAdd(learnerId, 0); // Race window!
  ```
  It also suggested `Thread.Sleep(5)` inside worker tasks to force overlap.
* **My Decision:** **Rejected (Lock-Free Collections & `Thread.Sleep`) / Edited (Test Structure)**
* **Why I Rejected / Edited It:**
  * **Race condition caught:** Independent concurrent collections do **not** make compound check-then-act sequences atomic. Two threads could simultaneously observe `_enrolled.Count < _capacity` and over-subscribe the course, or race between enrollment and waitlist insertion.
  * I kept a single private monitor lock (`lock (_sync)`) across all reads (`GetSnapshot`) and mutations (`Enroll`, `Drop`).
  * For the test, I dropped `Thread.Sleep` and used `Task.WaitAll` across parallel `Enroll` and `Drop` calls.
* **Files Informed:** `CourseWaitlistService.cs`, `Tests.cs`, `DESIGN_SPEC.md` (Section 5).
* **Verification:** Verified locally with `dotnet run -- --test`.

---

## Interaction 4: Cross-Version .NET Compatibility (.NET 8, .NET 9, .NET 10+)

* **My Prompt:**
  > "I ran `dotnet run -- --test` on my Windows machine and hit a framework launch failure because I have .NET 10 (`10.0.15`) installed while the `.csproj` targets `net8.0`. How do I make it compatible across .NET 8 and .NET 10 without breaking `dotnet run`?"
* **AI Suggestion Summary:**
  Suggested adding `<RollForward>LatestMajor</RollForward>` to `CourseWaitlist.csproj` (keeping `net8.0` LTS as the base target while automatically rolling forward on .NET 9, .NET 10, and newer runtimes) rather than multi-targeting `<TargetFrameworks>net8.0;net10.0</TargetFrameworks>`.
* **My Decision:** **Accepted (`<RollForward>LatestMajor</RollForward>`)**
* **Why:** Multi-targeting fails to build if a reviewer only has .NET 8 installed and breaks bare `dotnet run` (requiring `-f`). Using `net8.0` + `RollForward=LatestMajor` runs out-of-the-box on .NET 8, .NET 9, and .NET 10+ with zero extra flags.
* **Files Informed:** `CourseWaitlist.csproj`, `README.md`.
* **Verification:** Verified locally on Windows (.NET 10.0.15) with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.

---

## Interaction 5: Pre-Submission Edge-Case & Concurrency Audit

* **My Prompt:**
  > "Critically evaluate my submission against the assessment rubric—check for subtle state-corruption bugs, concurrency test blind spots, and untested edge cases."
* **AI Review Findings:**
  Flagged three gaps: (1) `Drop()` removed the enrolled learner and dequeued waitlist nodes *before* calling `IsEligible()`, risking lost waitlisted learners and broken invariants if a policy throws; (2) the concurrency test ran `Enroll` and `Drop` in separate sequential phases instead of interleaving them; (3) constructor guards, multi/zero prerequisites, whitespace/case-insensitive `Drop`, re-enrollment after skip, and empty-waitlist `Drop` lacked dedicated tests.
* **My Decision:** **Accepted & Implemented**
* **What I Changed & Why:**
  * Refactored `Drop()` in `CourseWaitlistService.cs` to a **scan-then-commit** pattern (strong exception safety) and added `Drop_PolicyException_LeavesStateUnchangedAndPreservesInvariants`.
  * Upgraded the concurrency test to use a `ManualResetEventSlim` start gate with interleaved `Enroll`, `Drop`, `RevokeAll`, and a continuous concurrent `GetSnapshot()` invariant reader.
  * Added 6 focused edge-case tests (bringing the suite to 17 tests) and documented lazy drift detection on duplicate `Enroll` plus the zero-dependency test runner tradeoff in `DESIGN_SPEC.md`.
* **Files Informed:** `CourseWaitlistService.cs`, `Tests.cs`, `DESIGN_SPEC.md`, `README.md`.
* **Verification:** Built cleanly with `dotnet build` (`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, 0 warnings, 0 errors) and executed `dotnet run -- --test` locally on Windows (.NET 10.0.15) — all 17/17 tests passed with exit code `0`.

---

## Independent Verification Evidence

* [x] Built final project locally on Windows (.NET 10.0.15 via `RollForward=LatestMajor`) with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` — 0 warnings, 0 errors (`Build succeeded in 6.0s`).
* [x] Executed `dotnet run -- --test` locally on Windows (.NET 10.0.15) — 17/17 tests passed (exit code `0`).

### Verified Local Terminal Output

```text
> dotnet build
Restore complete (2.0s)
  CourseWaitlist net8.0 succeeded (3.3s) -> bin\Debug\net8.0\CourseWaitlist.dll

Build succeeded in 6.0s

> dotnet run -- --test
Running 17 focused tests for CourseWaitlistService...
----------------------------------------------------------------------------
[PASS] Constructor_InvalidArguments_ThrowExceptions
[PASS] Enroll_AvailableCapacity_Succeeds
[PASS] Enroll_WhenFull_JoinsWaitlistInFifoOrder
[PASS] Enroll_DuplicateRequests_AreIdempotent
[PASS] Enroll_IneligibleLearner_RejectedUpfront
[PASS] Enroll_MultipleAndZeroPrerequisites_EnforcedCorrectly
[PASS] Enroll_InvalidLearnerId_ReturnsInvalidRequest
[PASS] Drop_EmptyWaitlist_LeavesSeatOpenWithoutPromotion
[PASS] Drop_EnrolledLearner_PromotesEarliestEligibleFifo
[PASS] Drop_EligibilityDrift_SkipsAndRemovesIneligibleWaitlistedLearner
[PASS] Drop_AllWaitlistedIneligible_LeavesSeatOpenAndClearsQueue
[PASS] Drop_WaitlistedLearner_RemovesFromQueueWithoutPromotion
[PASS] Drop_CaseInsensitiveAndWhitespaceTrimmed_Succeeds
[PASS] Drop_ReEnrollAfterDropOrSkip_SucceedsCleanly
[PASS] Drop_DuplicateUnknownAndInvalid_DoNotCorruptState
[PASS] Drop_PolicyException_LeavesStateUnchangedAndPreservesInvariants
[PASS] Concurrency_InterleavedEnrollDropRevokeAndSnapshot_PreservesAllInvariants
----------------------------------------------------------------------------
Result: 17 passed, 0 failed, 17 total.
```
