# Planner Formal Specifications (ADR-010 / #270)

Executable Z3 SMT specifications for the `dotskit` upgrade planner model.

## What is verified

1. **Physical build/restore constraints (`physical-constraints.smt2` & `verify_planner.py`):**
   - **C1 (Restore)**, **C3 (ProjectReference DAG)**, and **C6 (Gated stage compilation)**: proves that hoisting a breaking per-module package bump (`src/package-versions/framework-openapi.props`, Swashbuckle 9 -> 10) into `shared` (stage 0) while its consumer (`Framework.OpenApi`) merges in a later stage is `unsat`, whereas coupling single-consumer `.props` to the consumer's stage is `sat`.
2. **Minimum stage count (`verify_planner.py`):**
   - Uses `z3.Optimize` on a 14-module template DAG to prove the global minimum is 6 stages (5 antichain levels + `shared`) vs 15 flat stages (`2.5x` fewer build gates).
3. **#270 5-atom lattice axioms (`verify_planner.py`):**
   - Proves commutativity, associativity, and idempotence (`unsat` on any counterexample) for joining template and team rules atom by atom (`impact`, `stage`, `merge`, `gate`, `allowForce`).
4. **Hard vs soft order invariant (`verify_planner.py`):**
   - Proves that hard dependency edges always dominate soft `compareTo` preferences.

## Running

```bash
pip install z3-solver
python spec/planner/verify_planner.py
```
