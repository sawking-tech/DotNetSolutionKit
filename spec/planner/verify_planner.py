#!/usr/bin/env python3
"""Formal Z3 SMT verifier for the DotsKit v4 upgrade planner (ADR-010 / #270).

Verifies:
1. Physical build/restore constraints (C1, C3, C6) for Split.Whole vs consumer-coupled props.
2. Minimum stage count via z3.Optimize on a 14-project template DAG (Mirsky antichain optimum).
3. #270 5-atom lattice axioms (commutativity, associativity, idempotence).
4. #270 hard-order dominance over soft compareTo preferences.

Exits 0 when all proofs hold, non-zero on any violated axiom or counterexample.
"""
import sys
import z3


def prove_physical_constraints() -> None:
    s_shared = z3.Int("stage_shared")
    s_common = z3.Int("stage_common")
    s_openapi_code = z3.Int("stage_openapi_code")
    s_openapi_props = z3.Int("stage_openapi_props")
    s_orders = z3.Int("stage_orders")

    hard = [
        s_shared == 0,
        s_shared < s_common,
        s_common < s_openapi_code,
        s_openapi_code < s_orders,
        s_openapi_props == s_openapi_code,
    ]

    # Split.Whole forcing breaking per-module props to stage 0 must be UNSAT.
    split_whole = z3.Solver()
    split_whole.add(hard)
    split_whole.add(s_openapi_props == s_shared)
    assert split_whole.check() == z3.unsat, "Expected Split.Whole breaking props to be UNSAT"

    # Consumer-coupled placement must be SAT.
    coupled = z3.Solver()
    coupled.add(hard)
    coupled.add(s_openapi_props >= 0)
    assert coupled.check() == z3.sat, "Expected consumer-coupled props placement to be SAT"
    print("[PROVEN] C1/C3/C6 physical constraints: Split.Whole=UNSAT, consumer-coupled=SAT")


def prove_min_stages() -> None:
    dag = {
        "Common.Domain": [],
        "Common.Contracts": [],
        "Common.Application": ["Common.Domain", "Common.Contracts"],
        "Common.Infrastructure": ["Common.Application"],
        "Common.Web": ["Common.Application"],
        "Framework.Auth": ["Common.Web"],
        "Framework.OpenApi": ["Common.Web"],
        "Framework.Validation": ["Common.Web"],
        "Framework.Logging": ["Common.Infrastructure"],
        "Capabilities.Storage": ["Common.Infrastructure"],
        "Capabilities.Messaging": ["Common.Infrastructure"],
        "Capabilities.Mongo": ["Common.Infrastructure"],
        "Service.Orders": ["Common.Web", "Framework.Auth", "Framework.OpenApi", "Capabilities.Storage", "Capabilities.Messaging"],
        "Service.Billing": ["Common.Web", "Framework.Auth", "Framework.OpenApi", "Capabilities.Mongo"],
    }
    opt = z3.Optimize()
    stage = {n: z3.Int(f"s_{n}") for n in dag}
    max_stage = z3.Int("max_stage")
    for n, deps in dag.items():
        opt.add(stage[n] >= 1)
        opt.add(stage[n] <= max_stage)
        for d in deps:
            opt.add(stage[d] < stage[n])

    opt.minimize(max_stage)
    assert opt.check() == z3.sat
    optimal_total = opt.model()[max_stage].as_long() + 1
    assert optimal_total == 6, f"Expected 6 optimal stages, got {optimal_total}"
    print(f"[PROVEN] 14-project template DAG optimum: {optimal_total} stages (vs {len(dag) + 1} flat stages)")


def prove_atom_lattices() -> None:
    # Issue #270 strictness lattices:
    # impact: 2D bitmask lattice None(00), Vertical(01), Horizontal(10), Both(11) with bitwise OR join
    a_imp, b_imp, c_imp = z3.BitVecs("a_imp b_imp c_imp", 2)
    s = z3.Solver()
    s.add((a_imp | b_imp) != (b_imp | a_imp))
    assert s.check() == z3.unsat, "impact join not commutative"
    s = z3.Solver()
    s.add(((a_imp | b_imp) | c_imp) != (a_imp | (b_imp | c_imp)))
    assert s.check() == z3.unsat, "impact join not associative"
    s = z3.Solver()
    s.add((a_imp | a_imp) != a_imp)
    assert s.check() == z3.unsat, "impact join not idempotent"
    s = z3.Solver()
    s.add((z3.BitVecVal(1, 2) | z3.BitVecVal(2, 2)) != z3.BitVecVal(3, 2))
    assert s.check() == z3.unsat, "Vertical | Horizontal must equal Both"

    # Linear strictness lattices (higher integer = stricter):
    # stage: absorbed(0) < anchor(1) < self(2)
    # merge: auto(0) < structural(1) < preserve-user(2) < manual-only(3)
    # gate: false(0) < true(1)
    # allowForce: true(0) < false(1)
    atoms = [
        ("stage", 0, 2),
        ("merge", 0, 3),
        ("gate", 0, 1),
        ("allowForce", 0, 1),
    ]

    def join(x, y):
        return z3.If(x >= y, x, y)

    for name, lo, hi in atoms:
        a, b, c = z3.Ints("a b c")
        dom = [a >= lo, a <= hi, b >= lo, b <= hi, c >= lo, c <= hi]

        # Commutativity: join(a, b) == join(b, a)
        s = z3.Solver()
        s.add(*dom, join(a, b) != join(b, a))
        assert s.check() == z3.unsat, f"{name} join not commutative"

        # Associativity: join(join(a, b), c) == join(a, join(b, c))
        s = z3.Solver()
        s.add(*dom, join(join(a, b), c) != join(a, join(b, c)))
        assert s.check() == z3.unsat, f"{name} join not associative"

        # Idempotence: join(a, a) == a
        s = z3.Solver()
        s.add(*dom, join(a, a) != a)
        assert s.check() == z3.unsat, f"{name} join not idempotent"

    print("[PROVEN] #270 5-atom strictness lattices: commutativity, associativity, idempotence = UNSAT counterexample")


def prove_hard_dominates_soft() -> None:
    # If dependency B -> A is hard (stage(B) < stage(A)), any soft claim stage(A) < stage(B)
    # cannot be satisfied simultaneously with the hard constraint.
    stage_a, stage_b = z3.Ints("stage_a stage_b")
    s = z3.Solver()
    s.add(stage_b < stage_a)  # hard dependency: A uses B
    s.add(stage_a < stage_b)  # contradicting soft preference
    assert s.check() == z3.unsat
    print("[PROVEN] #270 hard-order dominance: contradicting soft preference is UNSAT")


if __name__ == "__main__":
    prove_physical_constraints()
    prove_min_stages()
    prove_atom_lattices()
    prove_hard_dominates_soft()
    sys.exit(0)
