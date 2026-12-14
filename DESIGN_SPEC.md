# Design Specification: Course Waitlist Service Slice

**Author:** Anupam Verma  
**Date:** December 13, 2026  

## 1. Service Boundary & Scope

This implementation delivers a single bounded service slice for **one course offering** (`CourseWaitlistService`) with an in-memory store and a minimal CLI runner. Because no starter repository was supplied, the fallback minimal service + CLI approach is used.

**In Scope:**
* Enrolling an eligible learner when capacity is available.
* Adding an eligible learner to a FIFO waitlist when capacity is full.
* Dropping an enrolled learner and promoting the earliest eligible waitlisted learner.
* Dropping a waitlisted learner without affecting enrolled capacity.
* Idempotent handling of duplicate enrollments, duplicate drops, and invalid inputs.
* Thread-safe, exception-safe state transitions within a single process.

**Explicitly Out of Scope:**
* Frontend/UI, course catalog, multi-term registration, authentication/identity, payments, external databases, deployment manifests, and configurable policy engines.

---

## 2. Data Model & API Design

### Public Service Interface

| Operation | Signature | Behavior |
| :--- | :--- | :--- |
| **Enroll** | `EnrollmentResult Enroll(string? learnerId)` | Validates input, enforces idempotency, checks prerequisites, then enrolls if capacity allows or appends to FIFO waitlist. |
| **Drop** | `DropResult Drop(string? learnerId)` | Validates input; removes from waitlist if waiting, or removes from enrolled set and promotes the earliest eligible waitlisted learner. |
| **Inspect** | `CourseSnapshot GetSnapshot()` | Returns an immutable point-in-time copy of enrolled learners (unordered, backed by `HashSet<string>`) and FIFO waitlist order. |

### Result Types
Operations return explicit, typed result records (`EnrollmentResult`, `DropResult`) with status enums (`EnrollmentStatus`, `DropStatus`) rather than raw booleans or exceptions for expected business outcomes (e.g., `AlreadyEnrolled`, `Ineligible`, `NotFound`). Constructor invariants (`courseCode`, `capacity > 0`, non-null `prerequisitePolicy`) still fail fast with standard argument exceptions.

### Internal Data Structures
* `HashSet<string> _enrolled` (case-insensitive): `O(1)` membership checks, insertion, and removal.
* `LinkedList<string> _waitlistOrder` + `Dictionary<string, LinkedListNode<string>> _waitlistIndex`:
  * `O(1)` FIFO enqueue (`AddLast`) and dequeue (`RemoveFirst`).
  * `O(1)` duplicate detection before enqueueing (`AlreadyWaitlisted` position reporting performs a linear `O(N)` scan of `_waitlistOrder`).
  * `O(1)` mid-queue removal if a waitlisted learner drops before promotion.

---

## 3. State Invariants

Every public operation preserves the following invariants atomically:

1. **Capacity Bound:** `0 <= _enrolled.Count <= _capacity`
2. **Disjointness:** `_enrolled ∩ _waitlist == ∅` (a learner cannot be both enrolled and waitlisted).
3. **Uniqueness:** No duplicate learner IDs exist in `_enrolled` or `_waitlist` (normalized via `Trim()` and `StringComparer.OrdinalIgnoreCase`).
4. **Work-Conserving Promotion:** `_waitlist.Count > 0 ==> _enrolled.Count == _capacity` (an eligible waitlisted learner never remains waiting while a seat is open).
5. **FIFO Ordering:** Relative arrival order in `_waitlistOrder` is strictly preserved across promotions and mid-queue removals.

---

## 4. Prerequisite & Waitlist-Promotion Policy

### Stated Assumptions
1. **Upfront Eligibility Gate:** A learner must satisfy the course prerequisite rule (`IPrerequisitePolicy.IsEligible`) at enrollment time. Ineligible learners are rejected immediately (`EnrollmentStatus.Ineligible`) and are never placed on the waitlist.
2. **Eligibility Drift Policy (Skip-and-Remove):** Because a learner's eligibility can change between joining the waitlist and a seat opening (e.g., a prerequisite grade is rescinded or an academic hold is placed), `Drop()` re-verifies `IsEligible(candidateId)` at promotion time.
   * If the head-of-queue learner is no longer eligible, they are **skipped and removed** from the waitlist and recorded in `DropResult.SkippedIneligibleLearners`.
   * Scanning continues in FIFO order until an eligible learner is promoted or the waitlist is exhausted.
   * If all waitlisted learners were ineligible, the seat remains open (`DropStatus.DroppedNoPromotion`) and the waitlist is empty.
3. **Lazy Drift Detection on Duplicate Enroll:** If an already-waitlisted learner loses eligibility and submits a duplicate `Enroll()` request before a seat opens, `Enroll()` returns `EnrollmentStatus.AlreadyWaitlisted` without mutating queue state. Eligibility drift is enforced consistently at promotion time so idempotent retries remain side-effect-free.
4. **Strong Exception Safety on Promotion:** During `Drop()`, the waitlist eligibility scan completes *before* mutating `_enrolled`, `_waitlistOrder`, or `_waitlistIndex`. If a custom `IPrerequisitePolicy.IsEligible()` implementation throws an exception mid-scan, no state is modified, no waitlisted learner is lost, and all five invariants remain intact.

### Tradeoff: Skip-and-Remove vs. Retain-in-Queue
* **Why Skip-and-Remove was chosen:** Retaining ineligible learners in the queue creates head-of-line scanning overhead on every subsequent drop, inflates reported waitlist counts with non-promotable learners, and violates the work-conserving invariant (`waitlist > 0` while seats are open).
* **Tradeoff:** If a learner's prerequisite hold is temporary, they must re-enroll once resolved and lose their original queue position. In a full production system, this would be paired with a notification event telling the learner why they were removed.

---

## 5. Concurrency, Persistence & Testing Tradeoffs

* **Persistence:** In-memory only, per scope boundaries. No external database is introduced.
* **Concurrency:** All state reads (`GetSnapshot`) and mutations (`Enroll`, `Drop`) are serialized under a private monitor lock (`lock (_sync)`). For a single-offering, single-process service slice, a coarse-grained per-offering lock eliminates check-then-act race conditions (such as two concurrent requests over-subscribing the last seat or duplicate drops triggering double promotions) with minimal complexity and predictable latency.
* **Zero-Dependency Test Runner Tradeoff:** Automated tests live in `Tests.cs` (`dotnet run -- --test`) rather than a separate `xUnit` project. This was an intentional tradeoff for a standalone assessment so reviewers can build and run all 17 tests immediately in offline or restricted corporate environments with zero NuGet restores. In a production repository, tests would reside in a dedicated `CourseWaitlist.Tests` project integrated with `dotnet test`.
* **Production Evolution Path:** Moving to a multi-instance production service would replace the in-memory lock with a database transaction using row-level locking (`SELECT ... FOR UPDATE` on the course offering row) and unique constraints on `(course_id, learner_id)`, evaluate external prerequisite lookups outside the critical section, and emit domain events for promotions and skip-removals.
