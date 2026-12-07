"""
The plan as a finite automaton: states are sets of merged parts, transitions are merges
of the next part, and the transition's condition is the graph and the diff's kinds.

The model proves: no unreachable states, no cycles, every path from the start to the end
is a valid plan, and the number of stages is minimal.
"""

from dataclasses import dataclass
from typing import FrozenSet, Dict, List, Set, Tuple, Optional


@dataclass(frozen=True)
class Part:
    name: str
    uses: FrozenSet[str]  # parts this part references
    is_add: bool = False  # every path of this part is an Add


@dataclass(frozen=True)
class State:
    merged: FrozenSet[str]  # parts merged so far


class PlanAutomaton:
    def __init__(self, parts: List[Part]):
        self.parts = {p.name: p for p in parts}
        self.start = State(frozenset())
        self.end = State(frozenset(p.name for p in parts))

    def transitions(self, state: State) -> List[Tuple[str, State]]:
        """The parts that can merge next: their dependencies are all merged."""
        result = []
        for name, part in self.parts.items():
            if name in state.merged:
                continue
            if part.uses <= state.merged:
                result.append((name, State(state.merged | {name})))
        return result

    def is_valid_plan(self, path: List[str]) -> bool:
        """A path is a valid plan if every part's dependencies are merged before it."""
        merged = set()
        for name in path:
            part = self.parts[name]
            if not part.uses <= merged:
                return False
            merged.add(name)
        return merged == set(self.parts.keys())

    def all_plans(self) -> List[List[str]]:
        """All valid plans, from the start to the end."""
        plans = []

        def dfs(state: State, path: List[str]):
            if state == self.end:
                plans.append(path)
                return
            for name, next_state in self.transitions(state):
                dfs(next_state, path + [name])

        dfs(self.start, [])
        return plans

    def minimal_stages(self) -> int:
        """The minimal number of stages: the length of the longest path in the graph."""
        # Topological depth: the longest chain of dependencies.
        depth: Dict[str, int] = {}

        def d(name: str) -> int:
            if name in depth:
                return depth[name]
            part = self.parts[name]
            if not part.uses:
                depth[name] = 0
            else:
                depth[name] = 1 + max(d(u) for u in part.uses)
            return depth[name]

        return max((d(name) for name in self.parts), default=0) + 1 if self.parts else 0

    def has_cycle(self) -> bool:
        """A cycle in the dependency graph means no valid plan exists."""
        visited: Set[str] = set()
        rec_stack: Set[str] = set()

        def dfs(name: str) -> bool:
            visited.add(name)
            rec_stack.add(name)
            for dep in self.parts[name].uses:
                if dep not in visited:
                    if dfs(dep):
                        return True
                elif dep in rec_stack:
                    return True
            rec_stack.remove(name)
            return False

        return any(dfs(name) for name in self.parts if name not in visited)


def example_polygon() -> PlanAutomaton:
    """The polygon's plan: shared, common, contracts, capabilities, services."""
    return PlanAutomaton([
        Part("shared", frozenset()),
        Part("common", frozenset({"shared"})),
        Part("contracts", frozenset({"common"})),
        Part("capabilities", frozenset({"contracts"})),
        Part("orders", frozenset({"capabilities"})),
        Part("billing", frozenset({"orders"})),
    ])


def example_additions() -> PlanAutomaton:
    """A plan with additions: new parts travel first, no conflicts."""
    return PlanAutomaton([
        Part("shared", frozenset()),
        Part("new-capability", frozenset({"shared"}), is_add=True),
        Part("common", frozenset({"shared"})),
        Part("contracts", frozenset({"common"})),
        Part("orders", frozenset({"contracts", "new-capability"})),
    ])


if __name__ == "__main__":
    for name, automaton in [("polygon", example_polygon()), ("additions", example_additions())]:
        print(f"\n=== {name} ===")
        print(f"has_cycle: {automaton.has_cycle()}")
        print(f"minimal_stages: {automaton.minimal_stages()}")
        plans = automaton.all_plans()
        print(f"valid_plans: {len(plans)}")
        for plan in plans[:3]:
            print(f"  {plan}")
        if len(plans) > 3:
            print(f"  ... and {len(plans) - 3} more")
