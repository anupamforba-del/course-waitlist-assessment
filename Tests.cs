namespace CourseWaitlist;

public static class WaitlistTestSuite
{
    public static int RunAll()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("Constructor_InvalidArguments_ThrowExceptions", Constructor_InvalidArguments_ThrowExceptions),
            ("Enroll_AvailableCapacity_Succeeds", Enroll_AvailableCapacity_Succeeds),
            ("Enroll_WhenFull_JoinsWaitlistInFifoOrder", Enroll_WhenFull_JoinsWaitlistInFifoOrder),
            ("Enroll_DuplicateRequests_AreIdempotent", Enroll_DuplicateRequests_AreIdempotent),
            ("Enroll_IneligibleLearner_RejectedUpfront", Enroll_IneligibleLearner_RejectedUpfront),
            ("Enroll_MultipleAndZeroPrerequisites_EnforcedCorrectly", Enroll_MultipleAndZeroPrerequisites_EnforcedCorrectly),
            ("Enroll_InvalidLearnerId_ReturnsInvalidRequest", Enroll_InvalidLearnerId_ReturnsInvalidRequest),
            ("Drop_EmptyWaitlist_LeavesSeatOpenWithoutPromotion", Drop_EmptyWaitlist_LeavesSeatOpenWithoutPromotion),
            ("Drop_EnrolledLearner_PromotesEarliestEligibleFifo", Drop_EnrolledLearner_PromotesEarliestEligibleFifo),
            ("Drop_EligibilityDrift_SkipsAndRemovesIneligibleWaitlistedLearner", Drop_EligibilityDrift_SkipsAndRemovesIneligibleWaitlistedLearner),
            ("Drop_AllWaitlistedIneligible_LeavesSeatOpenAndClearsQueue", Drop_AllWaitlistedIneligible_LeavesSeatOpenAndClearsQueue),
            ("Drop_WaitlistedLearner_RemovesFromQueueWithoutPromotion", Drop_WaitlistedLearner_RemovesFromQueueWithoutPromotion),
            ("Drop_CaseInsensitiveAndWhitespaceTrimmed_Succeeds", Drop_CaseInsensitiveAndWhitespaceTrimmed_Succeeds),
            ("Drop_ReEnrollAfterDropOrSkip_SucceedsCleanly", Drop_ReEnrollAfterDropOrSkip_SucceedsCleanly),
            ("Drop_DuplicateUnknownAndInvalid_DoNotCorruptState", Drop_DuplicateUnknownAndInvalid_DoNotCorruptState),
            ("Drop_PolicyException_LeavesStateUnchangedAndPreservesInvariants", Drop_PolicyException_LeavesStateUnchangedAndPreservesInvariants),
            ("Concurrency_InterleavedEnrollDropRevokeAndSnapshot_PreservesAllInvariants", Concurrency_InterleavedEnrollDropRevokeAndSnapshot_PreservesAllInvariants)
        };

        var passed = 0;
        var failed = 0;

        Console.WriteLine($"Running {tests.Length} focused tests for CourseWaitlistService...");
        Console.WriteLine(new string('-', 76));

        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"[FAIL] {name}");
                Console.WriteLine($"       {ex.Message}");
            }
        }

        Console.WriteLine(new string('-', 76));
        Console.WriteLine($"Result: {passed} passed, {failed} failed, {tests.Length} total.");
        return failed == 0 ? 0 : 1;
    }

    private static (CourseWaitlistService Service, InMemoryPrerequisitePolicy Policy) CreateFixture(int capacity = 2)
    {
        var policy = new InMemoryPrerequisitePolicy(new[] { "CS101" });
        var service = new CourseWaitlistService("CS201", capacity, policy);
        return (service, policy);
    }

    private static void AssertInvariants(CourseWaitlistService service)
    {
        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.Count >= 0 && snap.EnrolledLearnerIds.Count <= snap.Capacity,
            $"Capacity bound violated: {snap.EnrolledLearnerIds.Count} not in [0, {snap.Capacity}]");

        var enrolledSet = new HashSet<string>(snap.EnrolledLearnerIds, StringComparer.OrdinalIgnoreCase);
        var waitlistSet = new HashSet<string>(snap.WaitlistedLearnerIds, StringComparer.OrdinalIgnoreCase);

        Assert(enrolledSet.Count == snap.EnrolledLearnerIds.Count, "Duplicate learner found in enrolled set.");
        Assert(waitlistSet.Count == snap.WaitlistedLearnerIds.Count, "Duplicate learner found in waitlist.");
        Assert(!enrolledSet.Overlaps(waitlistSet), "Learner cannot be both enrolled and waitlisted.");

        if (snap.WaitlistedLearnerIds.Count > 0)
        {
            Assert(snap.EnrolledLearnerIds.Count == snap.Capacity,
                "Invariant violated: waitlist is non-empty while course has open capacity.");
        }
    }

    private static void Constructor_InvalidArguments_ThrowExceptions()
    {
        var policy = new InMemoryPrerequisitePolicy(new[] { "CS101" });

        AssertThrows<ArgumentException>(() => _ = new CourseWaitlistService("", 2, policy),
            "Empty course code should throw ArgumentException.");
        AssertThrows<ArgumentException>(() => _ = new CourseWaitlistService("   ", 2, policy),
            "Whitespace course code should throw ArgumentException.");
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new CourseWaitlistService("CS201", 0, policy),
            "Zero capacity should throw ArgumentOutOfRangeException.");
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new CourseWaitlistService("CS201", -5, policy),
            "Negative capacity should throw ArgumentOutOfRangeException.");
        AssertThrows<ArgumentNullException>(() => _ = new CourseWaitlistService("CS201", 2, null!),
            "Null prerequisite policy should throw ArgumentNullException.");
    }

    private static void Enroll_AvailableCapacity_Succeeds()
    {
        var (service, policy) = CreateFixture(capacity: 2);
        policy.SetCompletedCourses("alice", "CS101");

        var res = service.Enroll("alice");
        Assert(res.Status == EnrollmentStatus.Enrolled, $"Expected Enrolled, got {res.Status}");
        AssertInvariants(service);
    }

    private static void Enroll_WhenFull_JoinsWaitlistInFifoOrder()
    {
        var (service, policy) = CreateFixture(capacity: 2);
        foreach (var id in new[] { "l1", "l2", "l3", "l4" })
            policy.SetCompletedCourses(id, "CS101");

        Assert(service.Enroll("l1").Status == EnrollmentStatus.Enrolled, "l1 should enroll.");
        Assert(service.Enroll("l2").Status == EnrollmentStatus.Enrolled, "l2 should enroll.");

        var w1 = service.Enroll("l3");
        var w2 = service.Enroll("l4");

        Assert(w1.Status == EnrollmentStatus.Waitlisted && w1.WaitlistPosition == 1, "l3 should be waitlist #1.");
        Assert(w2.Status == EnrollmentStatus.Waitlisted && w2.WaitlistPosition == 2, "l4 should be waitlist #2.");

        var snap = service.GetSnapshot();
        Assert(snap.WaitlistedLearnerIds.SequenceEqual(new[] { "l3", "l4" }), "FIFO order mismatch.");
        AssertInvariants(service);
    }

    private static void Enroll_DuplicateRequests_AreIdempotent()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        policy.SetCompletedCourses("l1", "CS101");
        policy.SetCompletedCourses("l2", "CS101");

        Assert(service.Enroll("l1").Status == EnrollmentStatus.Enrolled, "l1 initial enroll.");
        Assert(service.Enroll("l1").Status == EnrollmentStatus.AlreadyEnrolled, "l1 duplicate enroll.");
        Assert(service.Enroll("  L1  ").Status == EnrollmentStatus.AlreadyEnrolled, "Case-insensitive trimmed duplicate enroll.");

        Assert(service.Enroll("l2").Status == EnrollmentStatus.Waitlisted, "l2 initial waitlist.");
        var dupWait = service.Enroll(" L2 ");
        Assert(dupWait.Status == EnrollmentStatus.AlreadyWaitlisted && dupWait.WaitlistPosition == 1,
            "l2 duplicate waitlist should preserve position 1.");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.Count == 1 && snap.WaitlistedLearnerIds.Count == 1,
            "Duplicate requests must not create duplicate records.");
        AssertInvariants(service);
    }

    private static void Enroll_IneligibleLearner_RejectedUpfront()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        policy.SetCompletedCourses("eligible", "CS101");

        var resOpen = service.Enroll("no-prereq");
        Assert(resOpen.Status == EnrollmentStatus.Ineligible, "Expected Ineligible when open.");

        Assert(service.Enroll("eligible").Status == EnrollmentStatus.Enrolled, "eligible should enroll.");
        var resFull = service.Enroll("no-prereq");
        Assert(resFull.Status == EnrollmentStatus.Ineligible, "Expected Ineligible when full.");

        Assert(service.GetSnapshot().WaitlistedLearnerIds.Count == 0, "Ineligible learner must not be waitlisted.");
        AssertInvariants(service);
    }

    private static void Enroll_MultipleAndZeroPrerequisites_EnforcedCorrectly()
    {
        var multiPolicy = new InMemoryPrerequisitePolicy(new[] { "CS101", "MATH101" });
        var multiService = new CourseWaitlistService("CS301", capacity: 2, multiPolicy);

        multiPolicy.SetCompletedCourses("partial", "CS101");
        multiPolicy.SetCompletedCourses("full", "cs101", "math101", "ENG101");

        Assert(multiService.Enroll("partial").Status == EnrollmentStatus.Ineligible,
            "Learner missing one of multiple prerequisites must be rejected.");
        Assert(multiService.Enroll("full").Status == EnrollmentStatus.Enrolled,
            "Learner with all required prerequisites (case-insensitive) should enroll.");
        AssertInvariants(multiService);

        var openPolicy = new InMemoryPrerequisitePolicy(Array.Empty<string>());
        var openService = new CourseWaitlistService("CS100", capacity: 1, openPolicy);
        Assert(openService.Enroll("anyone").Status == EnrollmentStatus.Enrolled,
            "Course with no prerequisites should allow any valid learner.");
        AssertInvariants(openService);
    }

    private static void Enroll_InvalidLearnerId_ReturnsInvalidRequest()
    {
        var (service, _) = CreateFixture(capacity: 1);
        Assert(service.Enroll(null).Status == EnrollmentStatus.InvalidRequest, "Null should be InvalidRequest.");
        Assert(service.Enroll("   ").Status == EnrollmentStatus.InvalidRequest, "Whitespace should be InvalidRequest.");
        AssertInvariants(service);
    }

    private static void Drop_EmptyWaitlist_LeavesSeatOpenWithoutPromotion()
    {
        var (service, policy) = CreateFixture(capacity: 2);
        policy.SetCompletedCourses("l1", "CS101");

        service.Enroll("l1");
        var drop = service.Drop("l1");

        Assert(drop.Status == DropStatus.DroppedNoPromotion, $"Expected DroppedNoPromotion, got {drop.Status}");
        Assert(drop.PromotedLearnerId is null, "No learner should be promoted when waitlist is empty.");
        Assert(drop.SkippedIneligibleLearners.Count == 0, "No learners should be skipped when waitlist is empty.");
        Assert(service.GetSnapshot().EnrolledLearnerIds.Count == 0, "Enrolled roster should be empty.");
        AssertInvariants(service);
    }

    private static void Drop_EnrolledLearner_PromotesEarliestEligibleFifo()
    {
        var (service, policy) = CreateFixture(capacity: 2);
        foreach (var id in new[] { "l1", "l2", "l3", "l4" })
            policy.SetCompletedCourses(id, "CS101");

        service.Enroll("l1");
        service.Enroll("l2");
        service.Enroll("l3");
        service.Enroll("l4");

        var drop = service.Drop("l1");
        Assert(drop.Status == DropStatus.DroppedAndPromoted, "Expected DroppedAndPromoted.");
        Assert(drop.PromotedLearnerId == "l3", $"Expected l3 to be promoted, got {drop.PromotedLearnerId}");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.Contains("l3"), "l3 should now be enrolled.");
        Assert(snap.WaitlistedLearnerIds.SequenceEqual(new[] { "l4" }), "Only l4 should remain on waitlist.");
        AssertInvariants(service);
    }

    private static void Drop_EligibilityDrift_SkipsAndRemovesIneligibleWaitlistedLearner()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        foreach (var id in new[] { "l1", "l2", "l3" })
            policy.SetCompletedCourses(id, "CS101");

        service.Enroll("l1");
        service.Enroll("l2");
        service.Enroll("l3");

        policy.RevokeAll("l2");

        var drop = service.Drop("l1");
        Assert(drop.Status == DropStatus.DroppedAndPromoted, "Expected DroppedAndPromoted.");
        Assert(drop.PromotedLearnerId == "l3", $"Expected l3 to be promoted past ineligible l2, got {drop.PromotedLearnerId}");
        Assert(drop.SkippedIneligibleLearners.SequenceEqual(new[] { "l2" }), "l2 should be recorded as skipped.");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.SequenceEqual(new[] { "l3" }), "l3 should be enrolled.");
        Assert(snap.WaitlistedLearnerIds.Count == 0, "l2 should have been removed per skip-and-remove policy.");
        AssertInvariants(service);
    }

    private static void Drop_AllWaitlistedIneligible_LeavesSeatOpenAndClearsQueue()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        policy.SetCompletedCourses("l1", "CS101");
        policy.SetCompletedCourses("l2", "CS101");

        service.Enroll("l1");
        service.Enroll("l2");

        policy.RevokeAll("l2");

        var drop = service.Drop("l1");
        Assert(drop.Status == DropStatus.DroppedNoPromotion, "Expected DroppedNoPromotion.");
        Assert(drop.PromotedLearnerId is null, "No one should be promoted.");
        Assert(drop.SkippedIneligibleLearners.SequenceEqual(new[] { "l2" }), "l2 should be skipped.");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.Count == 0, "Seat should remain open.");
        Assert(snap.WaitlistedLearnerIds.Count == 0, "Queue should be empty.");
        AssertInvariants(service);
    }

    private static void Drop_WaitlistedLearner_RemovesFromQueueWithoutPromotion()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        foreach (var id in new[] { "l1", "l2", "l3" })
            policy.SetCompletedCourses(id, "CS101");

        service.Enroll("l1");
        service.Enroll("l2");
        service.Enroll("l3");

        var drop = service.Drop("l2");
        Assert(drop.Status == DropStatus.RemovedFromWaitlist, "Expected RemovedFromWaitlist.");
        Assert(drop.PromotedLearnerId is null, "Dropping from waitlist must not trigger promotion.");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.SequenceEqual(new[] { "l1" }), "Enrolled roster must be unchanged.");
        Assert(snap.WaitlistedLearnerIds.SequenceEqual(new[] { "l3" }), "l3 should move to front of waitlist.");
        AssertInvariants(service);
    }

    private static void Drop_CaseInsensitiveAndWhitespaceTrimmed_Succeeds()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        policy.SetCompletedCourses("alice", "CS101");
        policy.SetCompletedCourses("bob", "CS101");

        Assert(service.Enroll("  alice  ").Status == EnrollmentStatus.Enrolled, "Trimmed alice should enroll.");
        Assert(service.Enroll("  bob ").Status == EnrollmentStatus.Waitlisted, "Trimmed bob should waitlist.");
        Assert(service.Drop("   ").Status == DropStatus.InvalidRequest, "Whitespace drop should be InvalidRequest.");

        var drop = service.Drop("  ALICE ");
        Assert(drop.Status == DropStatus.DroppedAndPromoted && drop.PromotedLearnerId == "bob",
            "Case-insensitive trimmed drop should remove alice and promote bob.");
        AssertInvariants(service);
    }

    private static void Drop_ReEnrollAfterDropOrSkip_SucceedsCleanly()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        policy.SetCompletedCourses("l1", "CS101");
        policy.SetCompletedCourses("l2", "CS101");

        service.Enroll("l1");
        service.Enroll("l2");

        // l2 loses eligibility and is skipped-and-removed when l1 drops.
        policy.RevokeAll("l2");
        var drop = service.Drop("l1");
        Assert(drop.Status == DropStatus.DroppedNoPromotion, "Expected DroppedNoPromotion.");

        // l1 re-enrolls cleanly into the open seat.
        Assert(service.Enroll("l1").Status == EnrollmentStatus.Enrolled, "Dropped learner l1 should re-enroll cleanly.");

        // l2 regains eligibility and re-joins the waitlist cleanly with no stale index entries.
        policy.SetCompletedCourses("l2", "CS101");
        var reWait = service.Enroll("l2");
        Assert(reWait.Status == EnrollmentStatus.Waitlisted && reWait.WaitlistPosition == 1,
            "Previously skipped learner l2 should re-join waitlist at position 1 once eligible.");
        AssertInvariants(service);
    }

    private static void Drop_DuplicateUnknownAndInvalid_DoNotCorruptState()
    {
        var (service, policy) = CreateFixture(capacity: 1);
        foreach (var id in new[] { "l1", "l2", "l3" })
            policy.SetCompletedCourses(id, "CS101");

        service.Enroll("l1");
        service.Enroll("l2");
        service.Enroll("l3");

        Assert(service.Drop(null).Status == DropStatus.InvalidRequest, "Null drop should be InvalidRequest.");
        Assert(service.Drop("ghost").Status == DropStatus.NotFound, "Unknown learner should be NotFound.");

        var firstDrop = service.Drop("l1");
        Assert(firstDrop.Status == DropStatus.DroppedAndPromoted && firstDrop.PromotedLearnerId == "l2",
            "First drop should promote l2.");

        var secondDrop = service.Drop("l1");
        Assert(secondDrop.Status == DropStatus.NotFound, "Repeated drop must return NotFound.");

        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.SequenceEqual(new[] { "l2" }), "l2 must remain enrolled.");
        Assert(snap.WaitlistedLearnerIds.SequenceEqual(new[] { "l3" }), "l3 must still be waitlisted.");
        AssertInvariants(service);
    }

    private static void Drop_PolicyException_LeavesStateUnchangedAndPreservesInvariants()
    {
        var inner = new InMemoryPrerequisitePolicy(new[] { "CS101" });
        var policy = new FaultInjectingPrerequisitePolicy(inner);
        var service = new CourseWaitlistService("CS201", capacity: 1, policy);

        foreach (var id in new[] { "l1", "l2", "l3" })
            inner.SetCompletedCourses(id, "CS101");

        service.Enroll("l1");
        service.Enroll("l2");
        service.Enroll("l3");

        // l2 is ineligible (would be skipped); l3 throws an exception during promotion scan.
        inner.RevokeAll("l2");
        policy.ThrowOnLearnerId = "l3";

        AssertThrows<InvalidOperationException>(() => _ = service.Drop("l1"),
            "Policy exception during promotion scan should propagate.");

        // Strong exception safety: neither l1 nor l2 nor l3 should have been mutated.
        var snap = service.GetSnapshot();
        Assert(snap.EnrolledLearnerIds.SequenceEqual(new[] { "l1" }), "l1 must remain enrolled on rollback.");
        Assert(snap.WaitlistedLearnerIds.SequenceEqual(new[] { "l2", "l3" }),
            "Waitlist must remain completely intact in FIFO order on rollback.");
        AssertInvariants(service);
    }

    private static void Concurrency_InterleavedEnrollDropRevokeAndSnapshot_PreservesAllInvariants()
    {
        // Part A: True interleaved storm — Enroll, Drop, RevokeAll, and continuous GetSnapshot
        // invariant verification all collide behind a ManualResetEventSlim start gate.
        const int stormCapacity = 5;
        const int stormLearners = 40;
        var (stormService, stormPolicy) = CreateFixture(capacity: stormCapacity);

        for (var i = 1; i <= stormLearners; i++)
            stormPolicy.SetCompletedCourses($"learner-{i}", "CS101");

        // Seed initial state so drops and promotions happen immediately alongside new enrolls.
        for (var i = 1; i <= 15; i++)
            stormService.Enroll($"learner-{i}");

        using var startGate = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        // Continuous concurrent reader verifying every intermediate snapshot satisfies all invariants.
        var readerTask = Task.Run(() =>
        {
            startGate.Wait();
            while (!cts.IsCancellationRequested)
            {
                AssertInvariants(stormService);
            }
        });

        var workers = new List<Task>();

        // Concurrent Enroll workers (including duplicates of seeded learners and brand-new learners).
        for (var i = 1; i <= stormLearners; i++)
        {
            var id = $"learner-{i}";
            workers.Add(Task.Run(() =>
            {
                startGate.Wait();
                stormService.Enroll(id);
                stormService.Enroll(id);
            }));
        }

        // Concurrent Drop workers (overlapping enrolled, waitlisted, and duplicate drops).
        for (var i = 1; i <= 20; i++)
        {
            var id = $"learner-{i}";
            workers.Add(Task.Run(() =>
            {
                startGate.Wait();
                stormService.Drop(id);
                stormService.Drop(id);
            }));
        }

        // Concurrent eligibility drift workers revoking prerequisites mid-flight.
        for (var i = 6; i <= 12; i++)
        {
            var id = $"learner-{i}";
            workers.Add(Task.Run(() =>
            {
                startGate.Wait();
                stormPolicy.RevokeAll(id);
            }));
        }

        // Release all workers and the continuous invariant reader simultaneously.
        startGate.Set();
        Task.WaitAll(workers.ToArray());
        cts.Cancel();
        readerTask.Wait();
        AssertInvariants(stormService);

        // Part B: Deterministic parallel count verification (80 parallel enrolls -> 10 parallel drops).
        const int capacity = 5;
        const int totalLearners = 40;
        var (service, policy) = CreateFixture(capacity: capacity);

        for (var i = 1; i <= totalLearners; i++)
            policy.SetCompletedCourses($"learner-{i}", "CS101");

        using var phaseGate = new ManualResetEventSlim(false);
        var enrollTasks = Enumerable.Range(1, totalLearners)
            .SelectMany(i => new[]
            {
                Task.Run(() => { phaseGate.Wait(); return service.Enroll($"learner-{i}"); }),
                Task.Run(() => { phaseGate.Wait(); return service.Enroll($"learner-{i}"); })
            })
            .ToArray();

        phaseGate.Set();
        Task.WaitAll(enrollTasks);
        AssertInvariants(service);

        var afterEnroll = service.GetSnapshot();
        Assert(afterEnroll.EnrolledLearnerIds.Count == capacity,
            $"Expected exactly {capacity} enrolled, got {afterEnroll.EnrolledLearnerIds.Count}.");
        Assert(afterEnroll.WaitlistedLearnerIds.Count == totalLearners - capacity,
            $"Expected {totalLearners - capacity} waitlisted, got {afterEnroll.WaitlistedLearnerIds.Count}.");

        using var dropGate = new ManualResetEventSlim(false);
        var toDrop = afterEnroll.EnrolledLearnerIds.ToArray();
        var dropTasks = toDrop
            .SelectMany(id => new[]
            {
                Task.Run(() => { dropGate.Wait(); return service.Drop(id); }),
                Task.Run(() => { dropGate.Wait(); return service.Drop(id); })
            })
            .ToArray();

        dropGate.Set();
        Task.WaitAll(dropTasks);
        AssertInvariants(service);

        var afterDrop = service.GetSnapshot();
        Assert(afterDrop.EnrolledLearnerIds.Count == capacity,
            $"Expected capacity {capacity} to be refilled from waitlist, got {afterDrop.EnrolledLearnerIds.Count}.");
        Assert(afterDrop.WaitlistedLearnerIds.Count == totalLearners - (2 * capacity),
            $"Expected {totalLearners - (2 * capacity)} remaining on waitlist, got {afterDrop.WaitlistedLearnerIds.Count}.");
    }

    private sealed class FaultInjectingPrerequisitePolicy : IPrerequisitePolicy
    {
        private readonly IPrerequisitePolicy _inner;

        public FaultInjectingPrerequisitePolicy(IPrerequisitePolicy inner) => _inner = inner;

        public string? ThrowOnLearnerId { get; set; }

        public bool IsEligible(string learnerId)
        {
            if (ThrowOnLearnerId is not null &&
                string.Equals(learnerId, ThrowOnLearnerId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Simulated prerequisite service failure for '{learnerId}'.");
            }

            return _inner.IsEligible(learnerId);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }
}
