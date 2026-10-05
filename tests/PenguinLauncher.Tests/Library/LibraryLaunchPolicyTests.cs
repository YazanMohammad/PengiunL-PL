using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public sealed class LibraryLaunchPolicyTests
{
    private static readonly Account A = new("a", "A", Platform.Epic, "subject-a", false);
    private static readonly Account B = new("b", "B", Platform.Epic, "subject-b", false);
    private static readonly Game Game = new("game", "Synthetic", Platform.Epic, "synthetic-path", "synthetic://launch", null, null, ["a", "b"]);
    private readonly LibraryLaunchPolicy policy = new();

    [Fact]
    public void AssociatedIdsDoNotInventCandidates()
    {
        var decision = policy.Resolve(Game, [A, B], null, null);
        Assert.Null(decision.TargetAccountId);
        Assert.Null(decision.FailureCode);
        Assert.Empty(decision.Candidates);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnverifiedInstalledPreferenceRemainsExplicit(bool requested)
    {
        var decision = policy.Resolve(Game, [A, B], requested ? "b" : null, requested ? null : "b");
        Assert.Equal("b", decision.TargetAccountId);
        Assert.Null(decision.FailureCode);
        Assert.Empty(decision.Candidates);
    }

    [Fact]
    public void RequestedTargetOverridesPreference()
    {
        var decision = policy.Resolve(Game, [A, B], "a", "b");
        Assert.Equal("a", decision.TargetAccountId);
    }

    [Theory]
    [InlineData("missing", "target_not_found")]
    [InlineData("b", "target_platform_mismatch")]
    public void InvalidExplicitTargetFails(string target, string failure)
    {
        var decision = policy.Resolve(Game, [A, B with { Platform = Platform.Steam }], target, null);
        Assert.Equal(failure, decision.FailureCode);
        Assert.Null(decision.TargetAccountId);
        Assert.Empty(decision.Candidates);
    }

    [Fact]
    public void VerifiedEntryRequiresMembershipForPreferences()
    {
        var verified = Game with { Memberships = [Member("a")] };
        var decision = policy.Resolve(verified, [A, B], null, "b");
        Assert.Equal("target_membership_required", decision.FailureCode);
        Assert.Null(decision.TargetAccountId);
    }

    [Fact]
    public void ConnectedSingleMemberIsSelected()
    {
        var decision = policy.Resolve(Game with { Memberships = [Member("a")] }, [A, B], null, null);
        Assert.Equal("a", decision.TargetAccountId);
        Assert.Null(decision.FailureCode);
    }

    [Fact]
    public void DisconnectedSingleOwnerDoesNotAutoSwap()
    {
        var decision = policy.Resolve(Game with { Memberships = [Member("a", false)] }, [A], null, null);
        Assert.Null(decision.TargetAccountId);
        Assert.Empty(decision.Candidates);
        Assert.Null(decision.FailureCode);
    }

    [Fact]
    public void DisconnectedMembershipAllowsExplicitPreference()
    {
        var decision = policy.Resolve(Game with { Memberships = [Member("a", false)] }, [A], "a", null);
        Assert.Equal("a", decision.TargetAccountId);
        Assert.Null(decision.FailureCode);
    }

    [Fact]
    public void OnlyEligibleExistingSamePlatformMembersAreCandidates()
    {
        var game = Game with
        {
            Memberships = [Member("a"), Member("b"), Member("missing"), Member("other-platform"),
            Member("inferred") with { Evidence = MembershipEvidence.Inferred }, Member("disconnected", false)]
        };
        Account Account(string id, Platform platform = Platform.Epic) => new(id, id, platform, id, false);
        var decision = policy.Resolve(game, [A, B, Account("other-platform", Platform.Steam), Account("inferred"), Account("disconnected")], null, null);
        Assert.Null(decision.TargetAccountId);
        Assert.Null(decision.FailureCode);
        Assert.Equal(["a", "b"], decision.Candidates.Select(a => a.Id));
    }

    private static GameMembershipInfo Member(string id, bool auto = true) =>
        new(id, MembershipEvidence.AuthenticatedLibrary, DateTimeOffset.UnixEpoch, !auto, auto);
}
