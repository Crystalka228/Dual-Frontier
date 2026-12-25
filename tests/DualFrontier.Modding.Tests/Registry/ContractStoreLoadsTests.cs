using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Registry;

/// <summary>
/// While mods are changed, the contracts of a load that leaves stand hidden beside those of what comes. They are
/// shown again when the change is refused.
/// </summary>
public sealed class ContractStoreLoadsTests
{
    private const string Out = "tests.contracts.out";
    private const string In = "tests.contracts.in";

    private readonly ModContractStore _store = new();
    private readonly Given _old = new(), _new = new();

    [Fact]
    public void AHiddenEntry_DoesNotBlockAnotherMod_AndIsNotGivenOut()
    {
        _store.Publish<IGiven>(Out, 1, _old);

        _store.Hide(Out, 1);

        _store.TryGet<IGiven>(out IGiven? none).Should().BeFalse();
        none.Should().BeNull();
        _store.Publish<IGiven>(In, 2, _new);
        Answer().Should().BeSameAs(_new);
    }

    [Fact]
    public void AnEntryThatIsNotHidden_StillBlocksAnotherMod()
    {
        _store.Publish<IGiven>(Out, 1, _old);

        Action publish = () => _store.Publish<IGiven>(In, 2, _new);

        publish.Should().Throw<InvalidOperationException>()
            .WithMessage($"*already published by mod '{Out}'. Mod '{In}' cannot overwrite it.");
        Answer().Should().BeSameAs(_old);
    }

    [Fact]
    public void ShownAgain_TheSameObjectAnswers()
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(Out, 2, _new);
        _store.RevokeAll(Out, 2);

        _store.Show(Out, 1);

        Answer().Should().BeSameAs(_old);
    }

    [Fact]
    public void RevokingOneLoad_LeavesTheOther()
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(Out, 2, _new);

        _store.RevokeAll(Out, 1);

        Answer().Should().BeSameAs(_new);
        _store.Show(Out, 1);
        Answer().Should().BeSameAs(_new, "nothing is left to be shown");
    }

    [Fact]
    public void RevokingAMod_TakesEveryLoad_AlsoAHiddenOne()
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(Out, 2, _new);

        _store.RevokeAll(Out);

        _store.TryGet<IGiven>(out _).Should().BeFalse();
        _store.Show(Out, 1);
        _store.TryGet<IGiven>(out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(In)]
    [InlineData(Out)]
    public void ShowingBesideAnotherOwner_IsAnError(string newcomer)
    {
        _store.Publish<IOther>(Out, 1, _old);
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(newcomer, 2, _new);

        Action show = () => _store.Show(Out, 1);

        show.Should().Throw<InvalidOperationException>().WithMessage($"*{Out}*{newcomer}*load 2*");
        Answer().Should().BeSameAs(_new);
        _store.TryGet<IOther>(out _).Should().BeFalse("nothing is shown by halves");
    }

    /// <summary>The code of a load that leaves can still run, in a handler for one.</summary>
    [Fact]
    public void WhatAHiddenLoadPublishes_IsHiddenToo()
    {
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(In, 2, _new);

        _store.Publish<IGiven>(Out, 1, _old);

        Answer().Should().BeSameAs(_new);
        _store.RevokeAll(In, 2);
        _store.TryGet<IGiven>(out _).Should().BeFalse();
        _store.Show(Out, 1);
        Answer().Should().BeSameAs(_old);
    }

    [Fact]
    public void TheSameLoad_ReplacesItsOwnContract()
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Publish<IGiven>(Out, 1, _new);

        Answer().Should().BeSameAs(_new);
        _store.Hide(Out, 1);
        _store.TryGet<IGiven>(out _).Should().BeFalse("the first one must not come out from under the second");
    }

    /// <summary>It runs beside what comes, and after a refusal it runs on.</summary>
    [Fact]
    public void AHiddenLoadThatAsks_GetsTheHiddenEntry_AndEveryOtherTheOneInForce()
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.Hide(Out, 1);
        _store.Hide(In, 2);
        _store.Publish<IGiven>(Out, 3, _new);

        AnswerFor(Out, 1).Should().BeSameAs(_old);
        AnswerFor(In, 2).Should().BeSameAs(_old, "it is that of another load that is hidden");
        AnswerFor(Out, 3).Should().BeSameAs(_new);
        AnswerFor("tests.contracts.other", 4).Should().BeSameAs(_new);
        Answer().Should().BeSameAs(_new);
    }

    [Fact]
    public void AHiddenLoadThatAsks_IsGivenNothingThatCameSince()
    {
        _store.Publish<IOther>("tests.contracts.other", 4, _old);
        _store.BeginHiding();
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(In, 2, _new);

        AnswerFor(Out, 1).Should().BeNull();
        _store.TryGet(Out, 1, out IOther? other).Should().BeTrue("a mod that stays was there before");
        other.Should().BeSameAs(_old);

        _store.Hide(Out, 5);
        AnswerFor(Out, 5).Should().BeNull("the change is still the same one");
        _store.Show(Out, 1);
        _store.Show(Out, 5);
        AnswerFor(Out, 1).Should().BeSameAs(_new, "it is hidden no more");
        _store.BeginHiding();
        _store.Hide(Out, 1);
        AnswerFor(Out, 1).Should().BeSameAs(_new, "for the next change it is one that was there before");
    }

    /// <summary>A mod that stays may publish its contract again in a handler, while others change.</summary>
    [Fact]
    public void AHiddenLoadThatAsks_StillFindsAModThatPublishesItsContractAgain()
    {
        _store.Publish<IGiven>(In, 1, _old);
        _store.BeginHiding();
        _store.Hide(Out, 2);

        _store.Publish<IGiven>(In, 1, _new);

        AnswerFor(Out, 2).Should().BeSameAs(_new);
        Answer().Should().BeSameAs(_new);
    }

    /// <summary>The last code of a mod runs behind the step that revokes its contracts, beside the new version.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHiddenLoadThatHasLeft_IsNotGivenTheContractOfTheOneThatCame(bool byLoad)
    {
        _store.Publish<IGiven>(Out, 1, _old);
        _store.BeginHiding();
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(In, 2, _new);

        if (byLoad)
            _store.RevokeAll(Out, 1);
        else
            _store.RevokeAll(Out);

        AnswerFor(Out, 1).Should().BeNull();
        Answer().Should().BeSameAs(_new);
    }

    /// <summary>A load that could not be shown again stays hidden for good, and the next change is one of its own.</summary>
    [Fact]
    public void ALoadThatStaysHidden_DoesNotHideFromALaterChangeWhatWasThereBeforeIt()
    {
        _store.BeginHiding();
        _store.Hide(Out, 1);
        _store.Publish<IGiven>(In, 2, _new);

        _store.BeginHiding();
        _store.Hide("tests.contracts.other", 3);

        AnswerFor("tests.contracts.other", 3).Should().BeSameAs(_new);
        AnswerFor(Out, 1).Should().BeSameAs(_new);
    }

    private IGiven? AnswerFor(string modId, int load)
        => _store.TryGet(modId, load, out IGiven? contract) ? contract : null;

    private IGiven? Answer() => _store.TryGet(out IGiven? contract) ? contract : null;

    public interface IGiven : IModContract { }

    public interface IOther : IModContract { }

    private sealed class Given : IGiven, IOther { }
}
