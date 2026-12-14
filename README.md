# Course Waitlist Service (C# / .NET 8, 9, 10+)

A minimal, zero-dependency C# service and CLI prototype implementing enrollment, dropping, and FIFO waitlist promotion for a single course offering.

## .NET Version Compatibility
`CourseWaitlist.csproj` targets `net8.0` LTS with `<RollForward>LatestMajor</RollForward>`. This ensures it builds and runs out-of-the-box with `dotnet run -- --test` on **.NET 8, .NET 9, .NET 10, and newer major versions** without requiring `-f` framework flags (verified locally on .NET 10.0.15).  
*(If running on an older .NET 6 or .NET 7 SDK, override the target inline: `dotnet run -p:TargetFramework=net6.0 -- --test`.)*

## Project Contents

* `CourseWaitlist.csproj` — .NET 8+ console project with `RollForward=LatestMajor` (zero external NuGet dependencies; warnings treated as errors).
* `Models.cs` — Typed result records, status enums, and `InMemoryPrerequisitePolicy`.
* `CourseWaitlistService.cs` — Core thread-safe, exception-safe service implementing `Enroll`, `Drop`, FIFO promotion, and `GetSnapshot`.
* `Tests.cs` — Focused automated test suite (17 tests covering constructor guards, capacity, waitlist FIFO, duplicates, multi/zero prerequisites, eligibility drift, case/whitespace normalization, re-enrollment, policy exception rollback, invalid/repeated drops, and interleaved concurrency).
* `Program.cs` — CLI entry point supporting `--test`, `--demo`, and interactive mode.
* `DESIGN_SPEC.md` — Service boundary, API design, state invariants, waitlist policy, concurrency/exception-safety approach, and tradeoffs.
* `AI_USAGE_LOG.md` — Record of AI prompts, response excerpts/summaries, accept/edit/reject decisions, and verification evidence.
* `Anupam_Verma_CourseWaitlist_Submission.pdf` — Compiled PDF summary of all written deliverables and test coverage.

---

## Setup & Run Instructions

### Prerequisites
* [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or later (verified on .NET 10.0.15)

### 1. Build the Project
```bash
dotnet build
```

### 2. Run the Automated Test Suite
```bash
dotnet run -- --test
```
Exits with code `0` if all 17 tests pass, or `1` on any failure.

### 3. Run the Non-Interactive Walkthrough Demo
```bash
dotnet run -- --demo
```

### 4. Run the Interactive CLI
```bash
dotnet run
```
Supported interactive commands:
* `grant <learnerId>` — Mark learner as having completed prerequisite `CS101`.
* `revoke <learnerId>` — Revoke learner's prerequisites (useful for testing eligibility drift).
* `enroll <learnerId>` — Attempt to enroll or waitlist the learner.
* `drop <learnerId>` — Drop an enrolled or waitlisted learner.
* `status` — Print current capacity, enrolled roster, and FIFO waitlist.
* `exit` — Quit the CLI.

---

## Limitations & Follow-Up Risks (Within Scope)

1. **In-Memory Volatility:** All enrollment, waitlist, and prerequisite records live in process memory and are lost on restart. A production service requires durable transactional storage.
2. **Single-Process Concurrency Boundary:** `lock (_sync)` guarantees atomicity only within one process instance. Horizontally scaled instances would require database row-level locking (`SELECT ... FOR UPDATE`) or a distributed lock per course offering.
3. **Synchronous Prerequisite Evaluation Under Lock:** `IPrerequisitePolicy.IsEligible()` is invoked inside `lock (_sync)` to keep eligibility checks atomic with in-memory state updates. While `Drop()` now guarantees strong exception safety if `IsEligible()` throws, holding the lock across external HTTP/DB calls in production would degrade throughput and risk deadlocks.
4. **No Learner Notification or Audit Trail:** When a waitlisted learner is promoted—or skipped and removed due to eligibility drift—the result is returned to the caller, but no persistent audit log or out-of-band notification (e.g., email/event) is emitted.
5. **Single Offering & Static Capacity:** Capacity is fixed at construction time. Supporting dynamic capacity increases (which would need to trigger immediate batch promotions from the waitlist) or capacity reductions was intentionally left out of scope.
6. **In-Process Test Runner:** Tests are compiled into the console assembly (`--test`) to guarantee offline, zero-NuGet-restore execution. In a production codebase, tests would be separated into a dedicated `CourseWaitlist.Tests` (`xUnit`) project.
