using DotsKit.Core.Planning;

namespace DotsKit.Tests.Planning;

/// <summary>
/// The diagram of a run's states (ADR-010): the machine's own steps, the two states that leave it, and the refusal of a
/// step the diagram never allows - a red check cannot jump to a commit, and a pause cannot be entered from a check of
/// the machine's own.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class RunStateDiagramTests
{
    private static StoredPlan Plan(RunState state, string? node = "shared") =>
        StoredPlan.Of([new("shared", [], [])], "3.0.0").At(state, node);

    [TestCase(RunState.Merging, RunState.Adapting)]
    [TestCase(RunState.Adapting, RunState.Checking)]
    [TestCase(RunState.Checking, RunState.Committed)]
    [TestCase(RunState.Checking, RunState.Advising)]
    [TestCase(RunState.Committed, RunState.Merging)]
    public void TheMachinesOwnSteps_AreTheDiagrams(RunState from, RunState to) =>
        Plan(from).At(to, "shared", mayEnterFromOutside: false).State.ShouldBe(to);

    /// <summary>The inferred repairs run inside the check (ADR-010): the reserved state enters no transition and no plan file.</summary>
    [Test]
    public void CompensatingInferred_IsReserved_AndEntersNoTransition()
    {
        Should.Throw<InvalidOperationException>(() => Plan(RunState.Checking).At(RunState.CompensatingInferred, "shared", mayEnterFromOutside: false));
        Should.Throw<InvalidOperationException>(() => Plan(RunState.CompensatingInferred).At(RunState.Checking, "shared", mayEnterFromOutside: false));
    }

    /// <summary>A red check cannot commit the node: the step from Checking to Committed needs the check's green, which is a step of its own.</summary>
    [Test]
    public void ACheckThatNeverRanRedToGreen_CannotCommit()
    {
        var error = Should.Throw<InvalidOperationException>(() => Plan(RunState.Adapting).At(RunState.Committed, "shared", mayEnterFromOutside: false));
        error.Message.ShouldContain("Adapting");
        error.Message.ShouldContain("Committed");
        error.Message.ShouldContain("--continue");
    }

    /// <summary>A pause and a conflict leave the machine: they are entered of the machine's own step only by a check or a merge.</summary>
    [Test]
    public void APause_LeavesTheMachine_AndComesBackThroughContinue()
    {
        var paused = Plan(RunState.Advising).At(RunState.PausedOnGate, "shared", mayEnterFromOutside: false);
        paused.State.ShouldBe(RunState.PausedOnGate);
        Should.Throw<InvalidOperationException>(() => paused.At(RunState.Committed, "shared", mayEnterFromOutside: false));
        // The refusal names the states, not the type of their list.
        Should.Throw<InvalidOperationException>(() => paused.At(RunState.Committed, "shared", mayEnterFromOutside: false))
            .Message.ShouldNotContain("RunState[]");

        paused.At(RunState.Checking, "shared", mayEnterFromOutside: true).State.ShouldBe(RunState.Checking);
    }

    /// <summary>--continue after conflicts adapts the node that was left in them, never commits it straight away.</summary>
    [Test]
    public void ContinueAfterConflicts_AdaptsTheNode()
    {
        var conflicted = Plan(RunState.Merging).At(RunState.Conflicted, "shared", mayEnterFromOutside: false);
        // A merge stops where it stops, whatever state the run reached: only a pause is never in conflict at once.
        Plan(RunState.Adapting).At(RunState.Conflicted, "shared", mayEnterFromOutside: false).State.ShouldBe(RunState.Conflicted);
        Plan(RunState.Checking).At(RunState.Conflicted, "shared", mayEnterFromOutside: false).State.ShouldBe(RunState.Conflicted);
        Should.Throw<InvalidOperationException>(() => Plan(RunState.PausedOnGate).At(RunState.Conflicted, "shared", mayEnterFromOutside: false),
            "a run is never paused and in conflict at once");

        conflicted.At(RunState.Adapting, "shared", mayEnterFromOutside: true).State.ShouldBe(RunState.Adapting);
        Should.Throw<InvalidOperationException>(() => conflicted.At(RunState.Committed, "shared", mayEnterFromOutside: true));
    }

    /// <summary>A red check never pauses for a person before the advice: the step from Advising is the only way into a pause.</summary>
    [Test]
    public void ACheck_ReachesAPauseOnlyThroughTheAdvice()
    {
        RunStateDiagram.NextOf(RunState.Checking, fromOutside: false).ShouldNotContain(RunState.PausedOnGate);
        RunStateDiagram.NextOf(RunState.Advising, fromOutside: false).ShouldBe([RunState.PausedOnGate]);
    }

    /// <summary>Advising ends the machine: only the pause stands after it.</summary>
    [Test]
    public void Advising_EndsTheMachine() =>
        RunStateDiagram.NextOf(RunState.Advising, fromOutside: false).ShouldBe([RunState.PausedOnGate]);
}
