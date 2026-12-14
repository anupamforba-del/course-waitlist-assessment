namespace CourseWaitlist;

/// <summary>
/// Manages enrollment, dropping, and FIFO waitlist promotion for a single course offering.
/// Thread-safe within a single process via an internal monitor lock.
/// </summary>
public sealed class CourseWaitlistService
{
    private readonly object _sync = new();
    private readonly string _courseCode;
    private readonly int _capacity;
    private readonly IPrerequisitePolicy _prerequisitePolicy;

    // Preserves enrollment set with O(1) lookup.
    private readonly HashSet<string> _enrolled = new(StringComparer.OrdinalIgnoreCase);

    // LinkedList + Dictionary provides O(1) FIFO enqueue/dequeue, O(1) membership check,
    // and O(1) mid-queue removal when a waitlisted learner drops.
    private readonly LinkedList<string> _waitlistOrder = new();
    private readonly Dictionary<string, LinkedListNode<string>> _waitlistIndex = new(StringComparer.OrdinalIgnoreCase);

    public CourseWaitlistService(string courseCode, int capacity, IPrerequisitePolicy prerequisitePolicy)
    {
        if (string.IsNullOrWhiteSpace(courseCode))
            throw new ArgumentException("Course code must not be empty.", nameof(courseCode));
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Course capacity must be greater than zero.");

        _courseCode = courseCode.Trim();
        _capacity = capacity;
        _prerequisitePolicy = prerequisitePolicy ?? throw new ArgumentNullException(nameof(prerequisitePolicy));
    }

    public EnrollmentResult Enroll(string? learnerId)
    {
        if (string.IsNullOrWhiteSpace(learnerId))
        {
            return new EnrollmentResult(
                EnrollmentStatus.InvalidRequest,
                string.Empty,
                "Learner ID must be a non-empty string.");
        }

        var normalizedId = learnerId.Trim();

        lock (_sync)
        {
            // Idempotency checks first: duplicate requests never create duplicate records
            // and never mutate queue state (eligibility drift for waitlisted learners is
            // enforced lazily at promotion time).
            if (_enrolled.Contains(normalizedId))
            {
                return new EnrollmentResult(
                    EnrollmentStatus.AlreadyEnrolled,
                    normalizedId,
                    $"Learner '{normalizedId}' is already enrolled in {_courseCode}.");
            }

            if (_waitlistIndex.ContainsKey(normalizedId))
            {
                var pos = GetWaitlistPositionUnsafe(normalizedId);
                return new EnrollmentResult(
                    EnrollmentStatus.AlreadyWaitlisted,
                    normalizedId,
                    $"Learner '{normalizedId}' is already on the waitlist at position {pos}.",
                    pos);
            }

            // Upfront prerequisite check: ineligible learners are neither enrolled nor waitlisted.
            if (!_prerequisitePolicy.IsEligible(normalizedId))
            {
                return new EnrollmentResult(
                    EnrollmentStatus.Ineligible,
                    normalizedId,
                    $"Learner '{normalizedId}' does not satisfy prerequisites for {_courseCode}.");
            }

            if (_enrolled.Count < _capacity)
            {
                _enrolled.Add(normalizedId);
                return new EnrollmentResult(
                    EnrollmentStatus.Enrolled,
                    normalizedId,
                    $"Learner '{normalizedId}' enrolled in {_courseCode} ({_enrolled.Count}/{_capacity}).");
            }

            var node = _waitlistOrder.AddLast(normalizedId);
            _waitlistIndex[normalizedId] = node;
            var position = _waitlistOrder.Count;

            return new EnrollmentResult(
                EnrollmentStatus.Waitlisted,
                normalizedId,
                $"Course {_courseCode} is full. Learner '{normalizedId}' added to waitlist at position {position}.",
                position);
        }
    }

    public DropResult Drop(string? learnerId)
    {
        if (string.IsNullOrWhiteSpace(learnerId))
        {
            return new DropResult(
                DropStatus.InvalidRequest,
                string.Empty,
                null,
                Array.Empty<string>(),
                "Learner ID must be a non-empty string.");
        }

        var normalizedId = learnerId.Trim();

        lock (_sync)
        {
            // Case 1: Learner is on the waitlist (not enrolled). Remove from queue without altering capacity.
            if (_waitlistIndex.TryGetValue(normalizedId, out var waitNode))
            {
                _waitlistOrder.Remove(waitNode);
                _waitlistIndex.Remove(normalizedId);

                return new DropResult(
                    DropStatus.RemovedFromWaitlist,
                    normalizedId,
                    null,
                    Array.Empty<string>(),
                    $"Learner '{normalizedId}' removed from the waitlist. Enrolled capacity unchanged.");
            }

            // Case 2: Learner is neither enrolled nor waitlisted (covers duplicate drops and unknown IDs).
            if (!_enrolled.Contains(normalizedId))
            {
                return new DropResult(
                    DropStatus.NotFound,
                    normalizedId,
                    null,
                    Array.Empty<string>(),
                    $"Learner '{normalizedId}' is not enrolled or waitlisted in {_courseCode}.");
            }

            // Case 3: Enrolled learner dropped. Promote the earliest eligible learner from FIFO waitlist.
            // Policy: Ineligible learners encountered at the head of the queue are skipped and removed.
            // Strong exception safety: evaluate eligibility across the waitlist before mutating any state
            // so that an exception from IPrerequisitePolicy.IsEligible leaves all collections intact.
            var nodesToSkip = new List<LinkedListNode<string>>();
            LinkedListNode<string>? promotedNode = null;

            for (var node = _waitlistOrder.First; node is not null; node = node.Next)
            {
                if (_prerequisitePolicy.IsEligible(node.Value))
                {
                    promotedNode = node;
                    break;
                }

                nodesToSkip.Add(node);
            }

            // Commit phase: pure in-memory collection updates preserve all invariants atomically.
            _enrolled.Remove(normalizedId);

            var skipped = new List<string>(nodesToSkip.Count);
            foreach (var skipNode in nodesToSkip)
            {
                _waitlistOrder.Remove(skipNode);
                _waitlistIndex.Remove(skipNode.Value);
                skipped.Add(skipNode.Value);
            }

            string? promotedId = null;
            if (promotedNode is not null)
            {
                _waitlistOrder.Remove(promotedNode);
                _waitlistIndex.Remove(promotedNode.Value);
                _enrolled.Add(promotedNode.Value);
                promotedId = promotedNode.Value;
            }

            if (promotedId is not null)
            {
                return new DropResult(
                    DropStatus.DroppedAndPromoted,
                    normalizedId,
                    promotedId,
                    skipped,
                    $"Learner '{normalizedId}' dropped; learner '{promotedId}' promoted from waitlist.");
            }

            return new DropResult(
                DropStatus.DroppedNoPromotion,
                normalizedId,
                null,
                skipped,
                skipped.Count > 0
                    ? $"Learner '{normalizedId}' dropped; {skipped.Count} ineligible waitlisted learner(s) skipped and removed. Seat remains open."
                    : $"Learner '{normalizedId}' dropped; waitlist is empty. Seat remains open.");
        }
    }

    public CourseSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new CourseSnapshot(
                _courseCode,
                _capacity,
                _enrolled.ToArray(),
                _waitlistOrder.ToArray());
        }
    }

    private int GetWaitlistPositionUnsafe(string learnerId)
    {
        var index = 1;
        foreach (var id in _waitlistOrder)
        {
            if (string.Equals(id, learnerId, StringComparison.OrdinalIgnoreCase))
                return index;
            index++;
        }

        return -1;
    }
}
