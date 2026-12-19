using Xunit;

namespace Workbench.Checks;

public sealed class NotificationPlannerTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 13, 0, 0, DateTimeKind.Utc);
    private static AssignmentSnapshot A(string user, string role, bool current = true, DateTime? due = null) => new(user, role, due, current);
    private static RequestSnapshot R(string status, params AssignmentSnapshot[] assignments) =>
        new(90001, "Fix export", "ERNIE Web", status, "Dev", new DateTime(2027, 1, 15), assignments);
    private static RequestChange Change(RequestSnapshot? before, RequestSnapshot? after, string actor = "Actor") =>
        new(before, after, @"AETH\N1", actor, Now);

    public static TheoryData<string, RequestSnapshot?, RequestSnapshot?, string, string> Cases => new()
    {
        // name, before, after, expected "recipient:Kind[+Also]" list joined by |
        { "create notifies assignees", null, R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), "Actor", "Ann:NewlyAssigned|Bob:NewlyAssigned" },
        { "new programmer", R("Pending Programming", A("Ann", "Programmer")), R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Contributor - Programming Contributor")), "Actor", "Bob:NewlyAssigned" },
        { "reassigned", R("Programming In Progress", A("Ann", "Programmer")), R("Programming In Progress", A("Bob", "Programmer"), A("Ann", "Programmer", false)), "Actor", "Ann:Unassigned|Bob:NewlyAssigned" },
        { "unassigned", R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Tester")), R("Pending Programming", A("Ann", "Programmer")), "Actor", "Bob:Unassigned" },
        { "returned from review", R("Pending Programming Peer Review", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), R("Programming In Progress", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), "Actor", "Ann:Returned|Bob:StatusChanged" },
        { "returned by reviewer is not echoed", R("Pending Programming Peer Review", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), "Bob", "Ann:Returned" },
        { "ready for review", R("Programming In Progress", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), R("Pending Programming Peer Review", A("Ann", "Programmer"), A("Bob", "Programmer Peer Reviewer")), "Ann", "Bob:ReadyForPeerReview" },
        { "forward status goes to programmer", R("Pending Programming", A("Ann", "Programmer")), R("Programming In Progress", A("Ann", "Programmer")), "Actor", "Ann:StatusChanged" },
        { "due date change", R("Pending Programming", A("Ann", "Programmer", due: new DateTime(2026, 12, 20))), R("Pending Programming", A("Ann", "Programmer", due: new DateTime(2026, 12, 29))), "Actor", "Ann:DueDateChanged" },
        { "target date change reaches every assignee", R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Tester")) , new RequestSnapshot(90001, "Fix export", "ERNIE Web", "Pending Programming", "Dev", new DateTime(2027, 2, 1), [A("Ann", "Programmer"), A("Bob", "Tester")]), "Actor", "Ann:DueDateChanged|Bob:DueDateChanged" },
        { "deleted", R("Pending Programming", A("Ann", "Programmer"), A("Bob", "Tester"), A("Old", "Lead", false)), null, "Actor", "Ann:Deleted|Bob:Deleted" },
        { "actor is never notified", R("Pending Programming", A("Ann", "Programmer")), R("Pending Programming", A("Ann", "Programmer"), A("Actor", "Tester")), "Actor", "" },
        { "actor match ignores case", R("Pending Programming", A("Ann", "Programmer")), R("Pending Programming", A("Ann", "Programmer"), A("actor", "Tester")), "ACTOR", "" },
        { "no change no mail", R("Pending Programming", A("Ann", "Programmer")), R("Pending Programming", A("Ann", "Programmer")), "Actor", "" },
        { "former assignees are ignored", R("Pending Programming", A("Ann", "Programmer", false)), R("Pending Programming", A("Ann", "Programmer", false)), "Actor", "" },
        { "merged: new assignee and status change is one email", R("Pending Programming", A("Ann", "Programmer")), R("Programming In Progress", A("Bob", "Programmer"), A("Ann", "Programmer", false)), "Actor", "Ann:Unassigned|Bob:NewlyAssigned+StatusChanged" },
        { "merged: due date and return is one email", R("Pending Programming Peer Review", A("Ann", "Programmer", due: new DateTime(2026, 12, 20))), R("Programming In Progress", A("Ann", "Programmer", due: new DateTime(2026, 12, 25))), "Actor", "Ann:Returned+DueDateChanged" },
        { "unknown status order is just a status change", R("Mystery", A("Ann", "Programmer")), R("Other mystery", A("Ann", "Programmer")), "Actor", "Ann:StatusChanged" },
    };

    [Theory, MemberData(nameof(Cases))]
    public void PlansTheExpectedEmails(string name, RequestSnapshot? before, RequestSnapshot? after, string actor, string expected)
    {
        var plan = NotificationPlanner.Plan(Change(before, after, actor));
        var actual = string.Join("|", plan.Select(n => n.RecipientUserName + ":" + n.Kind + string.Concat(n.AlsoKinds.Select(k => "+" + k))));
        Assert.True(expected == actual, $"{name}: expected '{expected}' but got '{actual}'");
        Assert.Equal(plan.Count, plan.Select(n => n.RecipientUserName.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void ReassignmentNamesTheNewHolder()
    {
        var plan = NotificationPlanner.Plan(Change(
            R("Pending Programming", A("Ann", "Programmer")), R("Pending Programming", A("Bob", "Programmer"))));
        Assert.Contains("reassigned to Bob", plan.Single(n => n.RecipientUserName == "Ann").Headline);
    }

    [Fact]
    public void EmailCarriesFactsAndSubject()
    {
        var plan = NotificationPlanner.Plan(Change(
            R("Programming In Progress", A("Ann", "Programmer", due: new DateTime(2026, 12, 20)), A("Bob", "Programmer Peer Reviewer")),
            R("Pending Programming Peer Review", A("Ann", "Programmer", due: new DateTime(2026, 12, 20)), A("Bob", "Programmer Peer Reviewer")), "Ann"));
        var mail = Assert.Single(plan);
        Assert.Equal("EWCR 90001 ready for peer review: Fix export", mail.Subject);
        Assert.Contains(mail.Facts, f => f.Label == "Status" && f.Value == "Programming In Progress → Pending Programming Peer Review");
        Assert.Contains(mail.Facts, f => f.Label == "Changed by" && f.Value == "Ann");
        Assert.Equal("Programmer Peer Reviewer", mail.Role);
    }

    [Fact]
    public void StatusOrderFromTblStatusDecidesDirection()
    {
        var order = new StatusOrder([("Other", "A", 2), ("Other", "B", 1)]);
        var change = Change(new RequestSnapshot(1, "t", "Other", "A", "", null, [A("Ann", "Programmer")]),
                            new RequestSnapshot(1, "t", "Other", "B", "", null, [A("Ann", "Programmer")]));
        Assert.Equal(NotificationKind.Returned, Assert.Single(NotificationPlanner.Plan(change, order)).Kind);
    }
}
