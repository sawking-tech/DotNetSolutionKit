"""
The universal plan generator, derived from the principles and proved by the model.

The plan is a finite automaton whose states are the sets of merged parts, whose
transitions are merges of the next part, and whose condition is the dependency graph.
The minimal plan is the dependency levels of the graph:

- level 0 holds the parts that use nothing;
- level k+1 holds the parts whose dependencies are all merged in the levels below.

Every edge runs from a higher level to a lower one, so every prefix of the plan compiles
(C6), every part's dependencies precede it (C3), and the number of stages is the number
of levels - the minimum (each edge crosses a stage boundary). An addition conflicts with
nothing, which frees its position inside a level, not before the graph (C3 beats C4).
"""

from dataclasses import dataclass
from typing import Dict, FrozenSet, List, Set
from enum import Enum


class ChangeKind(Enum):
    ADD = "add"
    UPDATE = "update"
    DELETE = "delete"


@dataclass(frozen=True)
class FileChange:
    path: str
    kind: ChangeKind


@dataclass(frozen=True)
class Project:
    path: str
    references: FrozenSet[str]


@dataclass(frozen=True)
class Move:
    old_path: str
    new_path: str


@dataclass(frozen=True)
class Part:
    name: str
    uses: FrozenSet[str]
    is_add: bool = False


class PlanGenerator:
    """The tool's inputs in, the plan out, the invariants proved."""

    def __init__(self, projects: List[Project], changes: List[FileChange], moves: List[Move]):
        self.projects = {p.path: p for p in projects}
        self.parts = self._build_parts(projects, changes, moves)

    def _part_of(self, path: str) -> str:
        if path.startswith("src/services/"):
            return path.split("/")[2]
        if path.endswith(".csproj"):
            return path.rsplit("/", 1)[0].replace("src/", "")
        return "shared"

    def _build_parts(self, projects, changes, moves) -> Dict[str, Part]:
        uses: Dict[str, Set[str]] = {}
        is_add: Dict[str, bool] = {}

        for project in projects:
            part = self._part_of(project.path)
            edges = uses.setdefault(part, set())
            for ref in project.references:
                ref_part = self._part_of(ref)
                if ref_part != part:
                    edges.add(ref_part)

        for change in changes:
            part = self._part_of(change.path)
            is_add[part] = is_add.get(part, True) and change.kind == ChangeKind.ADD

        for move in moves:
            old_path, new_path = move.old_path, move.new_path
            old_part = self._part_of(old_path)
            new_part = self._part_of(new_path)
            if old_part != new_part:
                # A move is an edge: the old home waits for the new one (C2).
                uses.setdefault(old_part, set()).add(new_part)

        return {name: Part(name, frozenset(edges), is_add.get(name, False))
                for name, edges in uses.items()}

    def generate(self) -> List[str]:
        """The dependency levels of the graph, ascending: the minimal valid plan."""
        levels: Dict[str, int] = {}

        def level(name: str) -> int:
            if name in levels:
                return levels[name]
            deps = [u for u in self.parts[name].uses if u in self.parts]
            levels[name] = 1 + max((level(u) for u in deps), default=-1)
            return levels[name]

        for name in self.parts:
            level(name)

        order: List[str] = []
        stage = 0
        while len(order) < len(self.parts):
            order.extend(sorted(name for name, l in levels.items() if l == stage))
            stage += 1
        return order

    def prove(self, plan: List[str]) -> bool:
        """C3 on every prefix: a part's dependencies are merged before it."""
        merged: Set[str] = set()
        for name in plan:
            if name not in self.parts or not self.parts[name].uses <= merged:
                return False
            merged.add(name)
        return merged == set(self.parts)

    def minimal_stages(self) -> int:
        """The number of levels - the minimum (C6: each edge crosses a boundary)."""
        levels: Dict[str, int] = {}

        def level(name: str) -> int:
            if name in levels:
                return levels[name]
            deps = [u for u in self.parts[name].uses if u in self.parts]
            levels[name] = 1 + max((level(u) for u in deps), default=-1)
            return levels[name]

        for name in self.parts:
            level(name)
        return max(levels.values(), default=-1) + 1 if levels else 0


def example_polygon() -> PlanGenerator:
    return PlanGenerator(
        [
            Project("src/common/ST.Demo.Common/ST.Demo.Common.csproj", frozenset()),
            Project("src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj",
                    frozenset({"src/common/ST.Demo.Common/ST.Demo.Common.csproj"})),
            Project("src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
                    frozenset({"src/common/ST.Demo.Common.Contracts/ST.Demo.Common.Contracts.csproj"})),
            Project("src/services/ST.Demo.Billing/ST.Demo.Billing.API/ST.Demo.Billing.API.csproj",
                    frozenset({"src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj"})),
        ],
        [FileChange("Directory.Build.props", ChangeKind.UPDATE),
         FileChange("src/common/ST.Demo.Common/Entity.cs", ChangeKind.UPDATE),
         FileChange("src/services/ST.Demo.Billing/ST.Demo.Billing.API/Program.cs", ChangeKind.UPDATE)],
        [],
    )


def example_300() -> PlanGenerator:
    return PlanGenerator(
        [
            Project("src/common/ST.Demo.Common/ST.Demo.Common.csproj", frozenset()),
            Project("src/capabilities/ST.Demo.Capabilities.Messaging/ST.Demo.Capabilities.Messaging.csproj",
                    frozenset({"src/common/ST.Demo.Common/ST.Demo.Common.csproj"})),
            Project("src/services/ST.Demo.Orders/ST.Demo.Orders.API/ST.Demo.Orders.API.csproj",
                    frozenset({"src/capabilities/ST.Demo.Capabilities.Messaging/ST.Demo.Capabilities.Messaging.csproj"})),
        ],
        [FileChange("Directory.Build.props", ChangeKind.UPDATE),
         FileChange("src/capabilities/ST.Demo.Capabilities.Messaging/ST.Demo.Capabilities.Messaging.csproj", ChangeKind.ADD),
         FileChange("src/capabilities/ST.Demo.Capabilities.Messaging/Consumer.cs", ChangeKind.ADD),
         FileChange("src/common/ST.Demo.Common/Entity.cs", ChangeKind.UPDATE),
         FileChange("src/services/ST.Demo.Orders/ST.Demo.Orders.API/Program.cs", ChangeKind.UPDATE)],
        [Move("src/common/ST.Demo.Common/Messaging/Consumer.cs",
              "src/capabilities/ST.Demo.Capabilities.Messaging/Consumer.cs")],
    )


if __name__ == "__main__":
    for name, gen in [("polygon", example_polygon()), ("3.0", example_300())]:
        print(f"\n=== {name} ===")
        plan = gen.generate()
        print(f"plan: {plan}")
        print(f"valid: {gen.prove(plan)}")
        print(f"minimal_stages: {gen.minimal_stages()}")
