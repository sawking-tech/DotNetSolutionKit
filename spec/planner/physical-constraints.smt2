; Formal SMT-LIB 2 specification of physical build/restore constraints (C1, C3, C6)
; for breaking per-module package bumps (e.g. Swashbuckle 9 -> 10 in Framework.OpenApi).
;
; Run with: z3 spec/planner/physical-constraints.smt2

(declare-const stage_shared Int)
(declare-const stage_common Int)
(declare-const stage_openapi_code Int)
(declare-const stage_openapi_props Int)
(declare-const stage_orders Int)

; Hard physical DAG constraints (C3: ProjectReference ordering)
(assert (= stage_shared 0))
(assert (< stage_shared stage_common))
(assert (< stage_common stage_openapi_code))
(assert (< stage_openapi_code stage_orders))

; C6 (Gated stage compilation on a breaking major package bump):
; Every intermediate stage builds All.sln, so the breaking package bump
; and its consuming module's code migration must land in the same stage.
(assert (= stage_openapi_props stage_openapi_code))

; Case 1: Split.Whole forces src/package-versions/framework-openapi.props into shared (stage 0).
(push)
(assert (= stage_openapi_props stage_shared))
(check-sat) ; Expected: unsat
(pop)

; Case 2: Consumer-coupled placement places single-consumer .props with its consumer stage.
(push)
(assert (>= stage_openapi_props 0))
(check-sat) ; Expected: sat
(pop)
