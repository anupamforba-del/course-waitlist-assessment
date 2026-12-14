namespace CourseWaitlist;

public enum EnrollmentStatus
{
    Enrolled,
    Waitlisted,
    AlreadyEnrolled,
    AlreadyWaitlisted,
    Ineligible,
    InvalidRequest
}

public enum DropStatus
{
    DroppedAndPromoted,
    DroppedNoPromotion,
    RemovedFromWaitlist,
    NotFound,
    InvalidRequest
}

public sealed record EnrollmentResult(
    EnrollmentStatus Status,
    string LearnerId,
    string Message,
    int? WaitlistPosition = null);

public sealed record DropResult(
    DropStatus Status,
    string DroppedLearnerId,
    string? PromotedLearnerId,
    IReadOnlyList<string> SkippedIneligibleLearners,
    string Message);

public sealed record CourseSnapshot(
    string CourseCode,
    int Capacity,
    IReadOnlyList<string> EnrolledLearnerIds,
    IReadOnlyList<string> WaitlistedLearnerIds);

public interface IPrerequisitePolicy
{
    bool IsEligible(string learnerId);
}

/// <summary>
/// Simple in-memory prerequisite registry for the bounded single-offering slice.
/// Supports runtime updates so eligibility drift on the waitlist can be tested deterministically.
/// </summary>
public sealed class InMemoryPrerequisitePolicy : IPrerequisitePolicy
{
    private readonly object _sync = new();
    private readonly HashSet<string> _requiredPrerequisites;
    private readonly Dictionary<string, HashSet<string>> _completedByLearner = new(StringComparer.OrdinalIgnoreCase);

    public InMemoryPrerequisitePolicy(IEnumerable<string> requiredPrerequisites)
    {
        _requiredPrerequisites = new HashSet<string>(
            requiredPrerequisites.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()),
            StringComparer.OrdinalIgnoreCase);
    }

    public void SetCompletedCourses(string learnerId, params string[] completedCourses)
    {
        if (string.IsNullOrWhiteSpace(learnerId))
            throw new ArgumentException("Learner ID must not be empty.", nameof(learnerId));

        lock (_sync)
        {
            _completedByLearner[learnerId.Trim()] = new HashSet<string>(
                completedCourses.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public void RevokeAll(string learnerId)
    {
        if (string.IsNullOrWhiteSpace(learnerId))
            return;

        lock (_sync)
        {
            _completedByLearner.Remove(learnerId.Trim());
        }
    }

    public bool IsEligible(string learnerId)
    {
        if (string.IsNullOrWhiteSpace(learnerId))
            return false;

        lock (_sync)
        {
            if (_requiredPrerequisites.Count == 0)
                return true;

            if (!_completedByLearner.TryGetValue(learnerId.Trim(), out var completed))
                return false;

            return _requiredPrerequisites.IsSubsetOf(completed);
        }
    }
}
