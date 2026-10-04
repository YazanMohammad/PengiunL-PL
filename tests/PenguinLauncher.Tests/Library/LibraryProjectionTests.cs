using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public class LibraryProjectionTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 10, 5, 0, 0, 0, TimeSpan.Zero);
    private readonly LibraryProjectionService _projection = new();

    [Fact]
    public void InferredHintsDoNotBecomeOwners()
    {
        var key = new GameKey(Platform.Steam, "42");
        var document = LibraryDocument.Empty with
        {
            Games = [GameFact(key, "steam-42")],
            Installations = [new(key, "synthetic-install", InstallationStatus.Installed, ObservedAt, false)],
            Memberships = [new(key, "a", null, null, MembershipEvidence.Inferred, ObservedAt, "scan"),
                new(key, "b", null, null, MembershipEvidence.Inferred, ObservedAt, "scan")]
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a"), Profile("b")]));

        Assert.Empty(game.AssociatedAccountIds);
        Assert.Empty(game.Memberships);
        Assert.Equal("steam-42", game.Id);
        Assert.Equal("synthetic-install", game.InstallPath);
        Assert.Equal(InstallationStatus.Installed, game.InstallationStatus);
        Assert.True(game.IsInstalled);
    }

    [Fact]
    public void OpaqueProductIdCaseIsDistinct()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [GameFact(new(Platform.Steam, "Ab"), "upper"), GameFact(new(Platform.Steam, "ab"), "lower")]
        };

        var games = _projection.Project(document, []);

        Assert.Equal(2, games.Length);
        Assert.Equal(new[] { "upper", "lower" }, games.Select(g => g.Id));
    }

    [Fact]
    public void SameTitleAcrossPlatformsIsDistinct()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [GameFact(new(Platform.Steam, "42"), "steam"), GameFact(new(Platform.Epic, "42"), "epic")]
        };

        Assert.Equal(2, _projection.Project(document, []).Length);
    }

    [Fact]
    public void TwoOwnersProduceOneCard()
    {
        var document = OwnedDocument() with
        {
            Bindings = [Binding("binding-b", "b"), Binding("binding-a", "a")],
            Memberships = [Membership("b", "binding-b"), Membership("a", "binding-a")]
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a"), Profile("b")]));

        Assert.Equal(new[] { "a", "b" }, game.AssociatedAccountIds.Order());
        Assert.Equal(new[] { "a", "b" }, game.Memberships.Select(m => m.AccountId));
        Assert.All(game.Memberships, m => Assert.True(m.CanAutoSelect));
    }

    [Fact]
    public void DisconnectedOwnerCannotAutoSelect()
    {
        var document = OwnedDocument() with { Bindings = [Binding("binding-a", "a") with { State = BindingState.Disconnected }] };

        var game = Assert.Single(_projection.Project(document, [Profile("a")]));

        Assert.Equal("a", Assert.Single(game.AssociatedAccountIds));
        var membership = Assert.Single(game.Memberships);
        Assert.False(membership.CanAutoSelect);
        Assert.True(membership.IsStale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrWrongPlatformAccountExcluded(bool wrongPlatform)
    {
        ImmutableArray<Account> accounts = wrongPlatform ? [Profile("a", Platform.Epic)] : [];
        var game = Assert.Single(_projection.Project(OwnedDocument(), accounts));

        Assert.Empty(game.AssociatedAccountIds);
        Assert.Empty(game.Memberships);
    }

    [Theory]
    [InlineData("missing_binding")]
    [InlineData("wrong_subject")]
    [InlineData("wrong_subject_case")]
    [InlineData("wrong_binding_case")]
    [InlineData("wrong_platform")]
    [InlineData("wrong_account")]
    [InlineData("wrong_game_case")]
    public void MismatchedMembershipCannotClaimOwnership(string mismatch)
    {
        var document = OwnedDocument();
        document = mismatch switch
        {
            "missing_binding" => document with { Bindings = [] },
            "wrong_subject" => document with { Memberships = [Membership("a", "binding-a") with { Subject = "other" }] },
            "wrong_subject_case" => document with { Memberships = [Membership("a", "binding-a") with { Subject = "Synthetic-subject" }] },
            "wrong_binding_case" => document with { Memberships = [Membership("a", "BINDING-A")] },
            "wrong_platform" => document with { Bindings = [Binding("binding-a", "a") with { Platform = Platform.Epic }] },
            "wrong_account" => document with { Bindings = [Binding("binding-a", "b")] },
            _ => document with { Memberships = [Membership("a", "binding-a") with { Key = new(Platform.Steam, "PRODUCT") }] }
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a"), Profile("b")]));

        Assert.Empty(game.AssociatedAccountIds);
        Assert.Empty(game.Memberships);
    }

    [Fact]
    public void AccountIdsRetainCaseInsensitiveMatching()
    {
        var document = OwnedDocument() with { Memberships = [Membership("A", "binding-a")] };

        var game = Assert.Single(_projection.Project(document, [Profile("a")]));

        Assert.Equal("a", Assert.Single(game.AssociatedAccountIds));
        Assert.Equal("a", Assert.Single(game.Memberships).AccountId);
    }

    [Fact]
    public void ConflictingPublicIdsAreRejected()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [GameFact(new(Platform.Steam, "42"), "collision"), GameFact(new(Platform.Epic, "other"), "collision")]
        };

        var error = Assert.Throws<LibraryProjectionException>(() => _projection.Project(document, []));

        Assert.Equal("invalid_identity", error.Error.Code);
        Assert.Equal("Library identity is invalid.", error.Error.Message);
        Assert.Equal(error.Error.Message, error.Message);
        Assert.DoesNotContain("collision", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void EmptyPublicIdentityIsRejected(string publicId)
    {
        var document = LibraryDocument.Empty with { Games = [GameFact(new(Platform.Steam, "product"), publicId)] };

        Assert.Equal("invalid_identity", Assert.Throws<LibraryProjectionException>(() => _projection.Project(document, [])).Error.Code);
    }

    [Fact]
    public void DuplicateGameKeyIsRejectedInsteadOfChoosingMetadata()
    {
        var key = new GameKey(Platform.Steam, "product");
        var document = LibraryDocument.Empty with { Games = [GameFact(key, "public-a"), GameFact(key, "public-b")] };

        Assert.Equal("invalid_identity", Assert.Throws<LibraryProjectionException>(() => _projection.Project(document, [])).Error.Code);
    }

    [Fact]
    public void UnknownInstallationIsNotReady()
    {
        var document = OwnedDocument() with
        {
            Installations = [new(new(Platform.Steam, "product"), "synthetic-install", InstallationStatus.Unknown, ObservedAt, true)]
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a")]));

        Assert.False(game.IsInstalled);
        Assert.False(game.CanPlay);
        Assert.False(game.CanInstall);
        Assert.Equal(InstallationStatus.Unknown, game.InstallationStatus);
    }

    [Fact]
    public void RemovingMembershipKeepsInstallation()
    {
        var document = OwnedDocument() with
        {
            Installations = [new(new(Platform.Steam, "product"), "synthetic-install", InstallationStatus.Installed, ObservedAt, false)]
        };
        Assert.Single(Assert.Single(_projection.Project(document, [Profile("a")])).AssociatedAccountIds);

        var game = Assert.Single(_projection.Project(document with { Memberships = [] }, [Profile("a")]));

        Assert.True(game.IsInstalled);
        Assert.True(game.CanPlay);
        Assert.Equal("synthetic-install", game.InstallPath);
        Assert.Empty(game.AssociatedAccountIds);
    }

    [Theory]
    [InlineData(InstallationStatus.Installed, true, "synthetic://launch", true, true, false)]
    [InlineData(InstallationStatus.NotInstalled, true, "synthetic://install", true, false, true)]
    [InlineData(InstallationStatus.NotInstalled, false, "synthetic://install", true, false, false)]
    [InlineData(InstallationStatus.NotInstalled, true, "", true, false, false)]
    [InlineData(InstallationStatus.NotInstalled, true, "synthetic://install", false, false, false)]
    [InlineData(InstallationStatus.Installed, true, "", true, false, false)]
    public void ActionsRequireKnownStatusAndValidatedMetadata(InstallationStatus status,
        bool validated, string uri, bool hasOwner, bool canPlay, bool canInstall)
    {
        var document = OwnedDocument() with
        {
            Games = [GameFact(new(Platform.Steam, "product"), "public") with { LaunchUri = uri, InstallActionValidated = validated }],
            Installations = [new(new(Platform.Steam, "product"), "", status, ObservedAt, false)],
            Memberships = hasOwner ? [Membership("a", "binding-a")] : []
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a")]));

        Assert.Equal(canPlay, game.CanPlay);
        Assert.Equal(canInstall, game.CanInstall);
    }

    [Fact]
    public void FailedOrInterruptedAttemptMarksRetainedMembershipStale()
    {
        var document = OwnedDocument() with { Health = [new("binding-a", null, ObservedAt, ObservedAt.AddDays(-1), "interrupted")] };

        var membership = Assert.Single(Assert.Single(_projection.Project(document, [Profile("a")])).Memberships);

        Assert.True(membership.IsStale);
        Assert.Equal(ObservedAt, membership.ObservedAt);
        Assert.Equal(MembershipEvidence.AuthenticatedLibrary, membership.Evidence);
    }

    [Fact]
    public void ValidatedLocalCacheIsEligibleWithoutPromotingEvidence()
    {
        var document = OwnedDocument() with
        {
            Bindings = [Binding("binding-a", "a") with { State = BindingState.LocalOnly }],
            Memberships = [Membership("a", "binding-a") with { Evidence = MembershipEvidence.LocalLibraryCache }]
        };

        var game = Assert.Single(_projection.Project(document, [Profile("a")]));

        Assert.Equal("a", Assert.Single(game.AssociatedAccountIds));
        Assert.Equal(MembershipEvidence.LocalLibraryCache, Assert.Single(game.Memberships).Evidence);
    }

    [Fact]
    public void ProjectionDoesNotMutateInputsOrShareMutableOwnerLists()
    {
        var document = OwnedDocument();
        ImmutableArray<Account> accounts = [Profile("a")];
        var game = Assert.Single(_projection.Project(document, accounts));
        game.AssociatedAccountIds.Clear();

        var again = Assert.Single(_projection.Project(document, accounts));

        Assert.Equal("a", Assert.Single(again.AssociatedAccountIds));
        Assert.Equal("a", Assert.Single(document.Memberships).AppAccountId);
        Assert.Equal("a", Assert.Single(accounts).Id);
        Assert.Single(document.Games);
    }

    [Fact]
    public void MissingInstallationObservationIsUnknown()
    {
        var game = Assert.Single(_projection.Project(OwnedDocument(), [Profile("a")]));

        Assert.Equal(InstallationStatus.Unknown, game.InstallationStatus);
        Assert.False(game.IsInstalled);
        Assert.False(game.CanPlay);
        Assert.False(game.CanInstall);
    }

    [Fact]
    public void ProjectionOrderDoesNotDependOnSnapshotArrayOrder()
    {
        var document = LibraryDocument.Empty with
        {
            Games = [GameFact(new(Platform.Epic, "product"), "epic"),
                GameFact(new(Platform.Steam, "b"), "steam-b"), GameFact(new(Platform.Steam, "a"), "steam-a")]
        };

        Assert.Equal(new[] { "steam-a", "steam-b", "epic" }, _projection.Project(document, []).Select(g => g.Id));
    }

    private static LibraryDocument OwnedDocument() => LibraryDocument.Empty with
    {
        Games = [GameFact(new(Platform.Steam, "product"), "public")],
        Bindings = [Binding("binding-a", "a")],
        Memberships = [Membership("a", "binding-a")]
    };

    private static LibraryBinding Binding(string id, string accountId) =>
        new(id, accountId, Platform.Steam, "synthetic-provider", "synthetic-subject", 0, BindingState.Connected);

    private static LibraryMembership Membership(string accountId, string bindingId) =>
        new(new(Platform.Steam, "product"), accountId, bindingId, "synthetic-subject",
            MembershipEvidence.AuthenticatedLibrary, ObservedAt, "revision-1");

    private static LibraryGame GameFact(GameKey key, string publicId, string name = "Synthetic game") =>
        new(key, publicId, name, "cover", "background", "synthetic://launch", true);

    private static Account Profile(string id, Platform platform = Platform.Steam) =>
        new(id, "Synthetic profile", platform, "synthetic-user", false);
}
