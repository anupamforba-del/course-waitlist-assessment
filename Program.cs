using CourseWaitlist;

if (args.Any(a => string.Equals(a, "--test", StringComparison.OrdinalIgnoreCase)))
{
    Environment.ExitCode = WaitlistTestSuite.RunAll();
    return;
}

if (args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase)))
{
    RunDemo();
    return;
}

RunInteractiveCli();

static void RunDemo()
{
    var policy = new InMemoryPrerequisitePolicy(new[] { "CS101" });
    var service = new CourseWaitlistService("CS201", capacity: 2, policy);

    foreach (var id in new[] { "alice", "bob", "charlie", "diana" })
        policy.SetCompletedCourses(id, "CS101");

    Console.WriteLine("=== Course Waitlist Demo (CS201, Capacity: 2, Prereq: CS101) ===");
    Console.WriteLine(service.Enroll("alice").Message);
    Console.WriteLine(service.Enroll("bob").Message);
    Console.WriteLine(service.Enroll("eve").Message);
    Console.WriteLine(service.Enroll("charlie").Message);
    Console.WriteLine(service.Enroll("diana").Message);

    Console.WriteLine("-> Revoking CS101 prerequisite for charlie (eligibility drift)...");
    policy.RevokeAll("charlie");

    var drop = service.Drop("alice");
    Console.WriteLine(drop.Message);
    if (drop.SkippedIneligibleLearners.Count > 0)
        Console.WriteLine($"Skipped & removed ineligible: {string.Join(", ", drop.SkippedIneligibleLearners)}");

    PrintSnapshot(service.GetSnapshot());
}

static void RunInteractiveCli()
{
    var policy = new InMemoryPrerequisitePolicy(new[] { "CS101" });
    var service = new CourseWaitlistService("CS201", capacity: 2, policy);

    Console.WriteLine("Course Waitlist CLI (Offering: CS201 | Capacity: 2 | Required Prereq: CS101)");
    Console.WriteLine("Commands: grant <id> | revoke <id> | enroll <id> | drop <id> | status | exit");

    while (true)
    {
        Console.Write("> ");
        var line = Console.ReadLine();
        if (line is null)
            break;

        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            continue;

        var cmd = parts[0].ToLowerInvariant();
        var arg = parts.Length > 1 ? parts[1] : null;

        switch (cmd)
        {
            case "grant":
                if (string.IsNullOrWhiteSpace(arg))
                {
                    Console.WriteLine("Usage: grant <learnerId>");
                }
                else
                {
                    policy.SetCompletedCourses(arg, "CS101");
                    Console.WriteLine($"Granted CS101 prerequisite to '{arg}'.");
                }
                break;

            case "revoke":
                if (string.IsNullOrWhiteSpace(arg))
                {
                    Console.WriteLine("Usage: revoke <learnerId>");
                }
                else
                {
                    policy.RevokeAll(arg);
                    Console.WriteLine($"Revoked prerequisites for '{arg}'.");
                }
                break;

            case "enroll":
                var enrollResult = service.Enroll(arg);
                Console.WriteLine($"[{enrollResult.Status}] {enrollResult.Message}");
                break;

            case "drop":
                var dropResult = service.Drop(arg);
                Console.WriteLine($"[{dropResult.Status}] {dropResult.Message}");
                if (dropResult.SkippedIneligibleLearners.Count > 0)
                    Console.WriteLine($"Skipped ineligible: {string.Join(", ", dropResult.SkippedIneligibleLearners)}");
                break;

            case "status":
                PrintSnapshot(service.GetSnapshot());
                break;

            case "exit":
            case "quit":
                return;

            default:
                Console.WriteLine("Unknown command. Use: grant <id>, revoke <id>, enroll <id>, drop <id>, status, exit");
                break;
        }
    }
}

static void PrintSnapshot(CourseSnapshot snap)
{
    Console.WriteLine($"Course: {snap.CourseCode} | Enrolled ({snap.EnrolledLearnerIds.Count}/{snap.Capacity}): [{string.Join(", ", snap.EnrolledLearnerIds)}] | Waitlist ({snap.WaitlistedLearnerIds.Count}): [{string.Join(", ", snap.WaitlistedLearnerIds)}]");
}
